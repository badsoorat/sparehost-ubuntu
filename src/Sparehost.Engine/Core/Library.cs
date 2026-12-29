using System.Text.Json;

namespace Sparehost.Engine;

/// <summary>
/// The machines of one Store: which there are, what each is doing, here and in other Sparehost processes. One per process.
/// It looks at the folder every two seconds, and at once when a machine's folder comes or goes.
/// </summary>
public sealed class Library : ILibrary
{
    readonly HostServices host;
    readonly Store store;
    readonly Func<GuestOS, IMachineKind> kinds;
    readonly MachineSwitches marks;
    readonly object gate = new();
    readonly Dictionary<string, MachineHost> hosts = [];
    readonly Dictionary<string, SetupJob> setups = [];
    readonly Timer timer;
    readonly FileSystemWatcher? watcher;
    IReadOnlyList<LibraryEntry> entries = [];
    string seen = "";
    bool disposed;

    /// <summary>How this process starts itself again. Tests put their own in.</summary>
    internal OwnProgram? Program { get; init; }

    public Library(HostServices host, Func<GuestOS, IMachineKind>? kinds = null)
    {
        (this.host, store, this.kinds) = (host, host.Store, kinds ?? Kinds.For);
        store.Prepare();
        marks = new MachineSwitches(store);
        try
        {
            watcher = new FileSystemWatcher(store.MachinesFolder) { NotifyFilter = NotifyFilters.DirectoryName };
            watcher.Created += (_, _) => Refresh(); watcher.Deleted += (_, _) => Refresh(); watcher.Renamed += (_, _) => Refresh();
            watcher.EnableRaisingEvents = true;
        }
        catch (IOException) { watcher = null; }   // no watch left on this computer: the timer finds it
        Refresh();
        timer = new Timer(_ => Refresh(), null, 2000, 2000);
    }

    /// <summary>Every machine, by name; one being made too (SettingUp, or failed: its job in Setups says which).</summary>
    public IReadOnlyList<LibraryEntry> Entries { get { lock (gate) return entries; } }
    public IReadOnlyList<ISetupJob> Setups { get { lock (gate) return setups.Values.ToList<ISetupJob>(); } }
    /// <summary>A machine came, went, changed its state, its name, its picture or a setting. Raised on any thread.</summary>
    public event Action? Changed;

    public LibraryEntry? Entry(string name) => Entries.FirstOrDefault(entry => entry.Machine.Name == name);
    public IRunningMachine? Running(string name) { lock (gate) return Own(name)?.Machine; }
    /// <summary>The machines this process runs now.</summary>
    public IReadOnlyList<MachineHost> RunningHere { get { lock (gate) return hosts.Values.Where(own => !own.Stopped.IsCompleted).ToList(); } }

    /// <summary>This process's own one, while it is on: a host that has just let its machine go is forgotten here. Inside the gate.</summary>
    MachineHost? Own(string name)
    {
        if (!hosts.TryGetValue(name, out var own)) return null;
        if (!own.Stopped.IsCompleted) return own;
        hosts.Remove(name);
        return null;
    }

    // MARK: What Home shows

    public DateTimeOffset? LastUsed(string name) => marks.LastUsed(name);
    public DateTimeOffset? Made(string name) => Directory.Exists(store.Directory(name)) ? Directory.GetCreationTimeUtc(store.Directory(name)) : null;
    /// <summary>Its last picture, 640 pixels wide; null when none was taken yet.</summary>
    public string? Thumbnail(string name) => Path.Combine(store.Directory(name), "thumbnail.png") is var path && File.Exists(path) ? path : null;
    /// <summary>Bytes it takes on disk. Reads its whole folder: not for the thread that draws.</summary>
    public long SpaceUsed(string name) => DiskSpace.Used(store.Directory(name));
    /// <summary>Memory of the machines that are on, here or in another process, for a new one's plan.</summary>
    public int MemoryInUseGiB => Entries.Where(entry => entry.State is EntryState.Starting or EntryState.Running or EntryState.Stopping or EntryState.RunningElsewhere).Sum(entry => entry.Machine.MemoryGiB);

    public void Refresh()
    {
        lock (gate)
        {
            if (disposed) return;
            var list = new List<LibraryEntry>();
            var machines = store.All().Where(machine => Path.GetFileName(store.Directory(machine.Name)) == machine.Name).ToList();
            // Setups other processes work on, also one whose machine has no folder yet.
            var other = Directory.EnumerateFiles(store.Root, "setup-*.lock").Select(path => Path.GetFileNameWithoutExtension(path)["setup-".Length..]);
            foreach (var name in other.Where(name => !setups.TryGetValue(name, out var job) || job.HasFailed).ToList())
                if (SetupJob.Find(store, name) is { } found) { Keep(found); found.Follow(); }

            foreach (var machine in machines)
            {
                var state = Own(machine.Name) is { } own ? own.State switch
                    {
                        RunState.Starting => EntryState.Starting, RunState.Running => EntryState.Running, RunState.Stopping => EntryState.Stopping, _ => EntryState.Stopped,
                    }
                    : setups.ContainsKey(machine.Name) || !machine.Installed && store.IsSettingUp(machine.Name) ? EntryState.SettingUp
                    : store.IsRunning(machine.Name) ? EntryState.RunningElsewhere : EntryState.Stopped;
                list.Add(new(machine, store.Directory(machine.Name), state));
            }
            foreach (var job in setups.Values.Where(job => machines.All(machine => machine.Name != job.Name)))
                list.Add(new(job.Placeholder, store.Directory(job.Name), EntryState.SettingUp));
            list.Sort((a, b) => string.CompareOrdinal(a.Machine.Name, b.Machine.Name));

            var now = string.Join('\n', list.Select(entry => $"{entry.State} {JsonSerializer.Serialize(entry.Machine, EngineJson.Options)}")) + setups.Count;
            if (now == seen) return;
            (seen, entries) = (now, list);
        }
        Changed?.Invoke();
    }

    // MARK: Start and stop

    public async Task<IRunningMachine> StartAsync(string name, CancellationToken cancel = default)
    {
        MachineHost own;
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (Own(name) is { } already) return already.Machine;
            own = MachineHost.Open(name, kinds(store.Load(name).Guest), host);
            hosts[name] = own;
        }
        own.Changed += Tell;
        _ = own.Stopped.ContinueWith(_ => Refresh(), TaskScheduler.Default);
        Tell();
        await own.StartAsync(cancel);
        return own.Machine;
    }

    void Tell()
    {
        var before = seen;
        Refresh();
        if (ReferenceEquals(before, seen)) Changed?.Invoke();   // nothing in the list changed, but its picture or its screen did
    }

    /// <summary>Returns when it is off. Throws Failure when it couldn't be shut down or turned off, and is still on.</summary>
    public async Task StopAsync(string name, bool force = false)
    {
        MachineHost? own;
        lock (gate) own = Own(name);
        if (own is not null)
        {
            if (force) { await own.TurnOffAsync(); await own.Stopped; return; }
            if (own.State != RunState.Stopping) await own.RequestStopAsync();
            await own.ShutDownAsync();
            return;
        }
        if (!store.IsRunning(name)) return;
        await Mailbox.AskAsync(MachineSettings.HostControl(store, name), "stop", new Dictionary<string, string> { ["force"] = force ? "true" : "false" }, TimeSpan.FromSeconds(30), () => store.IsRunning(name));
        await MachineHost.ShutDownElsewhereAsync(store, name, canRefuse: !force && Readable(name)?.Guest is null or GuestOS.MacOS or GuestOS.IOS);
        Refresh();
    }

    // MARK: Making, renaming, deleting

    public ISetupJob Create(CreateRequest request)
    {
        Store.ValidateName(request.Name);
        if (kinds(request.Os).Unavailable(host.Info) is { } why) throw new Failure(why);
        var job = new SetupJob(request, store);
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (setups.TryGetValue(request.Name, out var before) && !before.HasFailed || store.IsSettingUp(request.Name)) throw new Failure($"“{request.Name}” is still being set up.");
            if (store.Exists(request.Name) && store.Load(request.Name).Installed) throw new Failure($"“{request.Name}” already exists. Choose another name.");
            Keep(job);
        }
        Refresh();
        job.Begin(Program ?? OwnProgram.Current);
        return job;
    }

    void Keep(SetupJob job)
    {
        setups[job.Name] = job;
        job.Changed += () =>
        {
            if (job.State.Finished) lock (gate) if (setups.GetValueOrDefault(job.Name) == job) setups.Remove(job.Name);
            Tell();
        };
    }

    /// <summary>Takes a failed or stopped setup off Home, with what it left behind.</summary>
    public async Task DismissSetupAsync(string name)
    {
        lock (gate)
        {
            if (!setups.TryGetValue(name, out var job)) return;
            if (!job.HasFailed) throw new Failure("It is still being set up. Stop that first.");
            setups.Remove(name);
        }
        if (store.Exists(name) && !store.Load(name).Installed) await DeleteAsync(name);
        Refresh();
    }

    public async Task DeleteAsync(string name)
    {
        var folder = store.Directory(name);
        lock (gate)
        {
            if (store.IsSettingUp(name)) throw new Failure("It is still being set up. Stop that first.");
            if (Own(name) is not null || store.IsRunning(name)) throw new Failure($"“{name}” is on. Shut it down first.");
            setups.Remove(name);
        }
        await Task.Run(async () =>
        {
            if (Directory.Exists(folder))
            {
                // Held while its files go, so nothing starts it half way. The file that makes it a machine goes first.
                using var running = FileLock.Attempt(store.RuntimeLock(name)) ?? throw new Failure($"“{name}” is on. Shut it down first.");
                if (Readable(name) is { } machine) await Kinds.DeletingAsync(kinds(machine.Guest), machine, host);
                try { File.Delete(Path.Combine(folder, "machine.json")); Directory.Delete(folder, recursive: true); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new Failure($"Some of its files couldn't be deleted: {e.Message}"); }
            }
            File.Delete(store.SetupLog(name));
            marks.Forget(name);
        });
        Refresh();
    }

    /// <summary>Null when its file is missing or can't be read; such a machine can still be deleted.</summary>
    Machine? Readable(string name)
    {
        try { return store.Exists(name) ? store.Load(name) : null; }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException or Failure) { return null; }
    }

    /// <summary>The name its tab shows; empty or null goes back to its system's name. The folder's name stays its ID.</summary>
    public void Rename(string name, string? displayName)
    {
        var machine = store.Load(name);
        var text = displayName?.Trim();
        machine.DisplayName = string.IsNullOrEmpty(text) ? null : text.Length > 40 ? text[..40] : text;
        store.Save(machine);
        Refresh();
    }

    /// <summary>Changes a switch ("on"/"off"), memory or storage (GB) of a machine, on or off, wherever it runs.</summary>
    public async Task<SettingChange> SetAsync(string name, string setting, string value, CancellationToken cancel = default)
    {
        var change = await MachineSettings.SetAsync(host, name, setting, value, cancel);
        Tell();
        return change;
    }

    /// <summary>Saves new sizes, on or off; they apply the next time it starts. All are checked before any is kept.</summary>
    public void SaveSizes(string name, int? cores = null, int? memoryGiB = null, int? storageGiB = null)
    {
        var machine = store.Load(name);
        if (!machine.Installed) throw new Failure($"“{name}” is still being set up. Change its sizes when that's done.");
        var most = Math.Max(2, host.Info.Cores);
        var fewest = ResourcePlan.NeedsOf(machine.Guest, host.Info).MinimumCores;
        most = Math.Max(fewest, most);
        if (cores is { } count && (count < fewest || count > most)) throw new Failure($"“{name}” can have {fewest} to {most} cores on this computer.");
        if (memoryGiB is { } memory && ResourcePlan.MemoryRefusal(machine, memory, host.Info.MemoryBytes) is { } tooMuch) throw new Failure(tooMuch);
        if (storageGiB is { } storage && storage != machine.DiskGiB
            && (machine.IsAndroid ? Android.AndroidStorage.Refusal(store, machine, storage) : ResourcePlan.StorageRefusal(machine.Guest, storage, machine.DiskGiB, DiskSpace.Free(store.Root))) is { } no) throw new Failure(no);
        machine.Cpu = cores ?? machine.Cpu;
        machine.MemoryGiB = memoryGiB ?? machine.MemoryGiB;
        machine.DiskGiB = storageGiB ?? machine.DiskGiB;
        store.Save(machine);
        Refresh();
    }

    /// <summary>Turns off what this process still runs; setups go on by themselves.</summary>
    public void Dispose()
    {
        List<MachineHost> left;
        lock (gate) { if (disposed) return; disposed = true; left = [.. hosts.Values]; }
        timer.Dispose(); watcher?.Dispose();
        Task.WaitAll([.. left.Select(own => Task.Run(async () => await own.DisposeAsync()))], TimeSpan.FromSeconds(20));
        marks.Dispose();
    }
}
