using System.Runtime.InteropServices;
using Sparehost.App.Demo;
using Sparehost.Engine;

namespace Sparehost.App;

/// <summary>The running app: one process, one window. Starting Sparehost again brings that window to the front.</summary>
public sealed class SparehostApplication
{
    public const string Id = "io.github.badsoorat.sparehost";
    public const string Website = "https://github.com/badsoorat/sparehost-ubuntu";

    /// <summary>Sparehost's own shortcuts. While a machine's screen has the keyboard only F11 stays (see GiveShortcuts).</summary>
    static readonly (string Action, string[] Keys)[] Keys =
    [
        ("win.new", ["<Control>n"]), ("win.close-tab", ["<Control>w"]), ("win.preferences", ["<Control>comma"]),
        ("win.shortcuts", ["<Control>question"]), ("app.quit", ["<Control>q"]), ("machine.screenshot", ["<Control><Shift>s"]),
    ];
    const string FullScreen = "win.fullscreen";
    /// <summary>What a machine gets to shut down when the app is told to end, before it is turned off. `sparehost start` gives the same.</summary>
    static readonly TimeSpan Patience = TimeSpan.FromMinutes(1);

    readonly Adw.Application app;
    readonly DemoOptions? demo;
    AppServices? services;
    AppControl? control;
    MainWindow? window;
    bool elsewhere;
    /// <summary>GTK's number for "please don't log out now"; 0 while no machine is on.</summary>
    uint stay;
    /// <summary>When the first signal to end came (Environment.TickCount64); 0 before that.</summary>
    long asked;
    /// <summary>Asked to end a second time: what is still shutting down is turned off.</summary>
    readonly CancellationTokenSource atOnce = new();

    SparehostApplication(DemoOptions? demo)
    {
        this.demo = demo;
        // The desktop brings the running app forward when it is started again. A demo, or a test with a data folder of its
        // own, may run beside the real app, so those don't join it.
        app = Adw.Application.New(Id, demo is null && new Store().IsDefault ? Gio.ApplicationFlags.DefaultFlags : Gio.ApplicationFlags.NonUnique);
        // The desktop then tells the app that the session ends, and GTK leaves its main loop (Run goes on from there).
        app.RegisterSession = true;
        app.OnStartup += (_, _) => Prepare();
        app.OnActivate += (_, _) => Show(null);
    }

    void Show(string? machine)
    {
        if (services is null || elsewhere) return;
        (window ??= new MainWindow(app, services, GiveShortcuts)).Present();
        if (machine is not null) window.Open(machine);
    }

    /// <summary>The engine, once GTK is up. False when another copy of the app has this data folder: that one was asked to come forward.</summary>
    bool Connect()
    {
        if (demo is not null) { services = AppServices.ForDemo(demo); return true; }
        var store = new Store();
        services = AppServices.ForThisComputer(store);
        control = AppControl.Claim(store, services.Library, name => Ui.Post(() => Show(name)));
        if (control is not null)
        {
            services.Library.Changed += () => Ui.Post(HoldLogout);
            services.Updater?.Start();
            return true;
        }
        elsewhere = true;
        // On another thread: awaits come back to the main loop, and this is the main loop waiting.
        try { Task.Run(() => AppControl.ActivateAsync(store)).GetAwaiter().GetResult(); }
        catch (Exception e) when (e is Failure or IOException) { Console.Error.WriteLine($"sparehost: {e.Message}"); }
        return false;
    }

    /// <param name="demo">Made-up machines; null for the real ones.</param>
    public static int Run(DemoOptions? demo, string[]? args = null)
    {
        Adw.Module.Initialize();   // Gir.Core finds GLib and the rest only after this
        GLib.Functions.SetPrgname(Id);
        GLib.Functions.SetApplicationName("Sparehost");
        // One broken handler must not take running machines down with it.
        GLib.UnhandledException.SetHandler(error => Console.Error.WriteLine($"sparehost: {error}"));
        var running = new SparehostApplication(demo);
        // Logging out, shutting down the computer, `kill`, Ctrl+C or a closed terminal. The demo has nothing to lose.
        var signals = demo is not null ? [] : new[] { PosixSignal.SIGTERM, PosixSignal.SIGHUP, PosixSignal.SIGINT }
            .Select(signal => PosixSignalRegistration.Create(signal, running.AskedToEnd)).ToList();
        try { return running.app.RunWithSynchronizationContext(["sparehost", .. args ?? []]); }
        finally
        {
            // Nothing is on here, unless the session ended: GTK leaves the main loop at once then. Without the main loop this
            // program also outlives the desktop's own end, which GTK would take as its own.
            if (demo is null) Task.Run(running.ShutDownAllAsync).Wait();
            if (running.control is { } control) Task.Run(async () => await control.DisposeAsync()).Wait(TimeSpan.FromSeconds(5));
            running.services?.Dispose();
            // Only the copy that owned the window installs; a waiting update goes in now that everything is closed.
            if (running.control is not null) running.services?.Updater?.InstallAtQuit();
            signals.ForEach(signal => signal.Dispose());
        }
    }

    // MARK: Told to end

    /// <summary>While a machine is on, the desktop asks before it logs out or shuts down, and says why.</summary>
    void HoldLogout()
    {
        var on = RunningHere().Any();
        if (on && stay == 0) stay = app.Inhibit(window?.Window, Gtk.ApplicationInhibitFlags.Logout, "A virtual machine is running");
        else if (!on && stay != 0) { app.Uninhibit(stay); stay = 0; }
    }

    IEnumerable<string> RunningHere() => services is null ? [] : services.Library.Entries.Select(entry => entry.Machine.Name).Where(name => services.Library.Running(name) is not null);

    /// <summary>A signal came, on a thread of its own.</summary>
    void AskedToEnd(PosixSignalContext signal)
    {
        signal.Cancel = true;   // or .NET ends the program here, and its machines lose power
        var now = Environment.TickCount64;
        var first = Interlocked.CompareExchange(ref asked, now, 0);
        if (first == 0) Ui.Post(Leave);
        // Some send two signals together (SIGTERM and SIGHUP) and mean one.
        else if (now - first > 1000) atOnce.Cancel();
    }

    /// <summary>The window stays while the machines shut down; then the app quits as always.</summary>
    async void Leave()
    {
        await ShutDownAllAsync();
        app.Quit();
    }

    Task ShutDownAllAsync() => Task.WhenAll(RunningHere().Select(ShutDownAsync));

    /// <summary>Asks it to shut down and waits; when that takes too long or can't be, turns it off.</summary>
    async Task ShutDownAsync(string name)
    {
        try { await services!.Library.StopAsync(name).WaitAsync(Patience, atOnce.Token); return; }
        catch (Exception e) when (e is TimeoutException or OperationCanceledException) { }
        catch (Exception e) { Console.Error.WriteLine($"sparehost: {name}: {e.Message}"); }
        try { await services!.Library.StopAsync(name, force: true); }
        catch (Exception e) { Console.Error.WriteLine($"sparehost: {name}: {e.Message}"); }
    }

    void Prepare()
    {
        if (!Connect()) { app.Quit(); return; }
        var display = Gdk.Display.GetDefault()!;
        var css = Gtk.CssProvider.New();
        css.LoadFromString(Style.Css);
        Gtk.StyleContext.AddProviderForDisplay(display, css, 600);   // GTK_STYLE_PROVIDER_PRIORITY_APPLICATION
        // Our few icons travel with the program; an installed copy also has them in the system's own icon folder.
        Gtk.IconTheme.GetForDisplay(display).AddSearchPath(Path.Combine(AppContext.BaseDirectory, "Assets", "icons"));

        var quit = Gio.SimpleAction.New("quit", null);
        quit.OnActivate += (_, _) => { if (window is null) app.Quit(); else window.Close(); };
        app.AddAction(quit);
        GiveShortcuts(true);
        app.SetAccelsForAction(FullScreen, ["F11"]);
    }

    /// <summary>
    /// The app's shortcuts are looked at before the key reaches any widget, so Ctrl+W would close the tab instead of a window
    /// inside the machine. While the machine has the keyboard they are taken away, and every key goes to it.
    /// </summary>
    void GiveShortcuts(bool toApp)
    {
        foreach (var (action, keys) in Keys) app.SetAccelsForAction(action, toApp ? keys : []);
    }
}

/// <summary>The few styles libadwaita has no class for. Only its own named colours, so light, dark, accent and high contrast all follow.</summary>
static class Style
{
    public const string Css = """
        .machine-screen:focus-visible { outline: 2px solid alpha(@accent_color, 0.6); outline-offset: -2px; }
        .machine-screen.phone { border-radius: 28px; }
        flowboxchild.machine { padding: 0; border-radius: 12px; }
        flowboxchild.machine:focus-visible { outline: 2px solid alpha(@accent_color, 0.6); outline-offset: 2px; }
        .machine-picture { border-radius: 12px 12px 0 0; background-color: alpha(currentColor, 0.06); }
        .machine-picture.dimmed { opacity: 0.6; }
        .kind-tile { padding: 12px 3px; border-radius: 12px; font-weight: normal; }
        flowboxchild.kind { padding: 0; }
        .kind-tile.not-here image, .kind-tile.not-here .heading { opacity: 0.4; }
        .tag { padding: 2px 8px; border-radius: 99px; background-color: alpha(currentColor, 0.1); }
        .kind-tile:checked { background: @card_bg_color; box-shadow: inset 0 0 0 2px @accent_bg_color; }
        .kind-tile:checked image { color: @accent_color; }
        levelbar.space trough > block.filled { background-color: @accent_bg_color; }
        levelbar.space.short trough > block.filled { background-color: @error_bg_color; }
        """;
}
