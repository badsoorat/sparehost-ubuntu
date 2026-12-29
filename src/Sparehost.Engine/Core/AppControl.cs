namespace Sparehost.Engine;

/// <summary>
/// One app at a time, and the command line's way in: app.lock is held while the app runs, and app-control/ is its mailbox. With
/// the app open, `sparehost start NAME` starts the machine there, in a tab; a second copy of the app asks the first to show itself.
/// </summary>
public sealed class AppControl : IAsyncDisposable
{
    readonly FileLock running;
    readonly MailboxServer server;

    static string LockOf(Store store) => Path.Combine(store.Root, "app.lock");
    static string FolderOf(Store store) => Path.Combine(store.Root, "app-control");

    AppControl(FileLock running, Store store, ILibrary library, Action<string?> show)
    {
        this.running = running;
        server = new MailboxServer(FolderOf(store), async request =>
        {
            switch (request.Action)
            {
                case "activate":
                    show(null);
                    return new Dictionary<string, string> { ["state"] = "active" };
                case "open":
                    var name = request.Arguments.GetValueOrDefault("name") ?? throw new Failure("No virtual machine named");
                    if (!store.Exists(name) || !store.Load(name).Installed) throw new Failure($"VM '{name}' does not exist or isn't set up");
                    if (request.Arguments.GetValueOrDefault("show") == "true") show(name);
                    if (request.Arguments.GetValueOrDefault("start") == "true" && library.Running(name) is null && !store.IsRunning(name)) await library.StartAsync(name);
                    var state = library.Running(name)?.State ?? (store.IsRunning(name) ? RunState.Running : RunState.Stopped);
                    return new Dictionary<string, string> { ["name"] = name, ["state"] = MachineHost.Word(state), ["pid"] = Environment.ProcessId.ToString() };
                default: throw new Failure("Unknown app action");
            }
        });
    }

    /// <summary>
    /// Makes this process the app; null when another one is (ask it to come forward with <see cref="ActivateAsync"/>, and end).
    /// <paramref name="show"/> brings a machine's tab to the front, or with null the app itself; it is called on any thread.
    /// </summary>
    public static AppControl? Claim(Store store, ILibrary library, Action<string?> show)
    {
        store.Prepare();
        return FileLock.Attempt(LockOf(store)) is { } running ? new AppControl(running, store, library, show) : null;
    }

    public static bool IsRunning(Store store) => FileLock.IsHeld(LockOf(store));
    public static Task ActivateAsync(Store store) => Mailbox.AskAsync(FolderOf(store), "activate", null, TimeSpan.FromSeconds(5));
    internal static Task<IReadOnlyDictionary<string, string>> OpenAsync(Store store, string name, bool start, bool show, CancellationToken cancel) =>
        Mailbox.AskAsync(FolderOf(store), "open", new Dictionary<string, string> { ["name"] = name, ["start"] = start ? "true" : "false", ["show"] = show ? "true" : "false" },
            TimeSpan.FromMinutes(5), () => IsRunning(store), cancel);

    public async ValueTask DisposeAsync() { await server.DisposeAsync(); running.Dispose(); }
}
