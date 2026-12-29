using Sparehost.App.Demo;
using Sparehost.Engine;

namespace Sparehost.App;

/// <summary>
/// Everything the windows ask of the engine, in one place: the real engine for this computer, or made-up machines for --demo.
/// </summary>
public sealed class AppServices : IDisposable
{
    public required ILibrary Library { get; init; }
    public required IMachineSwitches Switches { get; init; }
    public required ISizeAdvice Sizes { get; init; }
    public required IAppSettings Settings { get; init; }
    public required IUpdates Updates { get; init; }
    public required ICatalog Catalog { get; init; }
    public required IAndroidTerms AndroidTerms { get; init; }
    public required IAppleDesk Apple { get; init; }
    /// <summary>Why this computer can't make that kind; null when it can.</summary>
    public required Func<GuestOS, string?> Unavailable { get; init; }
    public HostInfo Host { get; init; } = HostInfo.Current;
    /// <summary>Checks for new versions and installs one at quit; null in the demo.</summary>
    public Updater? Updater { get; init; }
    /// <summary>Set while the app shows made-up machines.</summary>
    public DemoOptions? Demo { get; init; }

    /// <summary>The switches the system inside keeps itself.</summary>
    public required IInsideSwitches Inside { get; init; }
    /// <summary>Changes a machine's switch, live where it can be; returns a line for the person when it can't work at once.</summary>
    public required Func<Machine, string, bool, Task<string?>> SetSwitch { get; init; }
    /// <summary>What a setup was asked for.</summary>
    public required Func<ISetupJob, CreateRequest> RequestOf { get; init; }
    /// <summary>Takes a failed setup off Home, with what it left behind.</summary>
    public required Func<ISetupJob, Task> DismissSetup { get; init; }
    /// <summary>Home's order.</summary>
    public required Func<IReadOnlyList<LibraryEntry>, IReadOnlyList<LibraryEntry>> InOrder { get; init; }
    readonly List<IDisposable> alsoDispose = [];

    public static AppServices ForDemo(DemoOptions options)
    {
        var switches = new DemoSwitches();
        var library = new DemoLibrary(options);
        return new AppServices
        {
            Demo = options, Library = library, Switches = switches, Sizes = new DemoSizes(library),
            Inside = new DemoInside(), RequestOf = job => ((DemoSetup)job).Request, InOrder = entries => entries,
            DismissSetup = job => { job.Cancel(); return Task.CompletedTask; },
            SetSwitch = async (machine, name, on) =>
            {
                switches.Set(machine, name, on);
                library.Raise();
                return library.Running(machine.Name) is { } running && !await running.ApplySwitchAsync(name, on) ? "Applies the next time it starts." : null;
            },
            Settings = new DemoSettings(), Updates = new DemoUpdates(), Catalog = new DemoCatalog(), AndroidTerms = new DemoTerms(options), Apple = new DemoApple(options),
            Unavailable = os => os switch
            {
                GuestOS.MacOS or GuestOS.IOS => Kinds.For(os).Unavailable(HostInfo.Current),
                GuestOS.Android when options.NoAndroid => "Google doesn't make its Android Emulator for computers with this kind of processor (Arm). Android works on computers with an Intel or AMD processor.",
                _ => null,
            },
        };
    }

    /// <summary>The machines in this store. Made on the main loop once GTK is up, since the clipboard needs a window system.</summary>
    public static AppServices ForThisComputer(Store store)
    {
        var switches = new MachineSwitches(store);
        var host = new HostServices(store, switches, new GtkHostClipboard());
        var library = new Library(host);
        var desk = new Sparehost.Engine.Android.AndroidDesk(host.Info);
        var settings = new AppSettings(store);
        var updater = new Updater(store, settings);
        var services = new AppServices
        {
            Library = library, Switches = switches, Sizes = new EngineSizes(host, library, desk), Settings = new EngineSettings(settings),
            Inside = new EngineInside(store), Catalog = new EngineCatalog(desk), Updates = new EngineUpdates(updater), Updater = updater, AndroidTerms = new EngineTerms(desk), Apple = new EngineApple(host),
            Unavailable = os => Kinds.For(os).Unavailable(host.Info),
            SetSwitch = async (machine, name, on) => (await library.SetAsync(machine.Name, name, on ? "on" : "off")).Note,
            RequestOf = job => ((SetupJob)job).Request,
            DismissSetup = job => library.DismissSetupAsync(job.Name),
            InOrder = entries =>
            {
                var order = HomeOrder.Sorted(entries.Select(e => new HomeOrder.Entry(e.Machine.Name, e.Machine.Title, library.LastUsed(e.Machine.Name), library.Made(e.Machine.Name))));
                return [.. order.Select(place => entries.First(e => e.Machine.Name == place.Name))];
            },
            Host = host.Info,
        };
        services.alsoDispose.AddRange([updater, settings, switches]);
        return services;
    }

    public void Dispose()
    {
        Library.Dispose();
        foreach (var part in alsoDispose) part.Dispose();
    }
}

// What the windows need beyond Contracts.cs. EngineServices.cs answers with the engine, Demo/ with made-up values.

/// <summary>A number the person may choose: from least to most, and what Sparehost would choose.</summary>
public sealed record SizeRange(int Least, int Most, int Recommended);

/// <summary>What a new or existing machine can have on this computer, and what to warn about.</summary>
public sealed record SizePlan(SizeRange Cores, SizeRange MemoryGiB, SizeRange StorageGiB)
{
    public long DownloadBytes { get; init; }
    public long NeededBytes { get; init; }
    public long FreeBytes { get; init; }
    public string? DiskWarning { get; init; }
    public string? MemoryWarning { get; init; }
    /// <summary>Too little space or memory: it can't be made.</summary>
    public bool Blocked { get; init; }
}

public interface ISizeAdvice
{
    /// <summary>For a new one. <paramref name="version"/> is the chosen one's; a Windows disc that is here already needs no download.</summary>
    SizePlan ForNew(GuestOS os, string? version, bool discIsHere);
    /// <summary>For one that exists. Its storage's Least is what its disk has: storage only goes up.</summary>
    SizePlan ForExisting(Machine machine);
    /// <summary>Said when that much memory leaves this computer little; null when it leaves enough.</summary>
    string? MemoryCaution(int memoryGiB);
    /// <summary>Saves new sizes. They apply the next time the machine starts.</summary>
    void Save(string name, int? cores = null, int? memoryGiB = null, int? storageGiB = null);
}

/// <summary>Sparehost's own settings (`sparehost settings`).</summary>
public interface IAppSettings
{
    bool AskBeforeClosingTab { get; set; }
    bool KeepToolbarInFullScreen { get; set; }
    bool CheckForUpdates { get; set; }
    bool InstallUpdates { get; set; }
}

/// <summary>Passwordless and awake: the system inside keeps them, so they can be read and changed only while it runs.</summary>
public interface IInsideSwitches
{
    /// <summary>Null while it is off or still starting.</summary>
    Task<GuestState?> StateAsync(Machine machine);
    /// <summary>What a change needs from the person: the password it has now, and a new one.</summary>
    (bool Current, bool New) Needs(Machine machine, string name, bool on, GuestState state);
    Task<GuestState> ChangeAsync(Machine machine, string name, bool on, string password, string newPassword);
}

/// <summary>The updater, as Preferences shows it.</summary>
public interface IUpdates
{
    /// <summary>"0.1.0".</summary>
    string Version { get; }
    /// <summary>One line: "Up to date. Last checked today", "Checking…", "Version 0.1.1 installs when Sparehost quits".</summary>
    string Status { get; }
    bool Checking { get; }
    event Action? Changed;
    Task CheckAsync();
}

/// <summary>One choice in New Virtual Machine's version list.</summary>
public sealed record VersionChoice(string Version, string Title, bool Recommended);

/// <summary>The systems and phones that can be made.</summary>
public interface ICatalog
{
    IReadOnlyList<VersionChoice> Versions(GuestOS os);
    IReadOnlyList<string> Phones { get; }
}

/// <summary>Google's terms for its Android files: only the person can agree to them, once.</summary>
public interface IAndroidTerms
{
    bool Agreed { get; }
    string Address { get; }
    /// <summary>The terms' text as Google publishes it.</summary>
    Task<string> TextAsync(CancellationToken cancel = default);
    void Agree();
}
