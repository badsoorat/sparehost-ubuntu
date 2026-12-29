using Sparehost.Engine;
using Sparehost.Engine.Apple;

namespace Sparehost.App;

/// <summary>
/// A machine's tab: its screen while it runs, a spinner while it starts, and a page with Start while it is off. Its actions
/// ("machine.sound", "machine.shut-down"...) are what the header bar, the bottom bar and the menu press.
/// A macOS or iPhone machine has no screen here: its page says whose window it is in, and what is left to do.
/// </summary>
public sealed class MachinePage
{
    // Linux's numbers for a phone's own buttons (KEY_BACK, KEY_HOMEPAGE, KEY_APPSELECT, KEY_POWER); the phone's screen
    // takes the same ones in IScreen.Key.
    static readonly (string Name, string Icon, int Code)[] PhoneKeys =
        [("Back", "go-previous-symbolic", 158), ("Home", "go-home-symbolic", 172), ("Recents", "view-paged-symbolic", 580), ("Lock", "system-lock-screen-symbolic", 116)];

    static readonly Dictionary<string, int[]> SendKeys = new()
    {
        ["super"] = [125], ["alt-tab"] = [56, 15], ["ctrl-alt-delete"] = [29, 56, 111], ["ctrl-shift-esc"] = [29, 42, 1], ["f11"] = [87],
    };

    readonly AppServices services;
    readonly MainWindow window;
    readonly Gtk.Stack stack = Gtk.Stack.New();
    readonly ScreenView screen = new();
    readonly Adw.StatusPage off = Adw.StatusPage.New(), starting = Adw.StatusPage.New(), elsewhere = Adw.StatusPage.New();
    readonly List<ToDoList> toDo = [];
    readonly Gtk.Button start;
    readonly Adw.Banner slow = Adw.Banner.New("");
    readonly Adw.ToolbarView frame = Adw.ToolbarView.New();
    readonly Gtk.Box narrowSwitches = Gtk.Box.New(Gtk.Orientation.Horizontal, 6);
    readonly Gtk.Button narrowFullScreen = Ui.IconButton("view-fullscreen-symbolic", "Full Screen", "win.fullscreen");
    readonly Dictionary<string, Gio.SimpleAction> actions = [];
    readonly Gio.SimpleAction systemKeys;
    IRunningMachine? running;
    LibraryEntry entry;
    string? problem;
    DateTime? stoppingSince;
    bool wantsKeyboard, closed;

    public MachinePage(AppServices services, MainWindow window, LibraryEntry entry)
    {
        (this.services, this.window, this.entry) = (services, window, entry);
        off.IconName = Words.Icon(entry.Machine.Guest);
        start = Ui.TextButton("_Start", Start, "pill", "suggested-action");
        start.Halign = Gtk.Align.Center;
        off.Child = HasScreen ? start : UnderStatus(start);
        // Gtk.Spinner, not Adw.Spinner: that one needs a newer libadwaita than Ubuntu 24.04 has.
        var spinner = Gtk.Spinner.New();
        spinner.Spinning = true;
        spinner.WidthRequest = spinner.HeightRequest = 32;
        spinner.Halign = Gtk.Align.Center;
        starting.Child = spinner;

        var place = Gtk.Box.New(Gtk.Orientation.Vertical, 0);
        var glass = screen.Widget;
        if (entry.Machine.IsPhone) glass.MarginTop = glass.MarginBottom = glass.MarginStart = glass.MarginEnd = 12;
        place.Append(glass);
        stack.AddNamed(off, "off");
        stack.AddNamed(starting, "starting");
        stack.AddNamed(place, "screen");
        if (!HasScreen)
        {
            elsewhere.IconName = Words.Icon(entry.Machine.Guest);
            foreach (var status in new[] { off, elsewhere }) status.AddCssClass("compact");   // the steps under it need the room
            var buttons = Gtk.Box.New(Gtk.Orientation.Horizontal, 12);
            buttons.Halign = Gtk.Align.Center;
            buttons.Append(Ui.TextButton("Shut _Down…", () => window.ShutDown(Machine.Name), "pill"));
            buttons.Append(Ui.TextButton("_Turn Off…", () => window.TurnOff(Machine.Name), "pill"));
            elsewhere.Child = UnderStatus(buttons);
            stack.AddNamed(elsewhere, "window");
        }
        stack.TransitionType = Gtk.StackTransitionType.Crossfade;

        slow.ButtonLabel = "_Turn Off…";
        slow.OnButtonClicked += (_, _) => window.TurnOff(Machine.Name);
        frame.AddTopBar(slow);
        frame.Content = stack;
        frame.AddBottomBar(BuildBar());

        screen.KeyboardChanged += taken => KeyboardChanged?.Invoke(taken);
        screen.KeyboardReleased += () => KeyboardReleased?.Invoke();
        screen.FirstPicture += () => ShowState();

        Actions = Gio.SimpleActionGroup.New();
        foreach (var name in Words.Switches(Machine.Guest)) AddSwitch(name);
        Add("start", Start);
        Add("shut-down", () => window.ShutDown(Machine.Name));
        Add("turn-off", () => window.TurnOff(Machine.Name));
        Add("screenshot", Screenshot);
        Add("settings", () => window.OpenSettings(Machine.Name));
        var keys = Gio.SimpleAction.New("keys", GLib.VariantType.String);
        keys.OnActivate += (_, args) => { if (Ui.Text(args.Parameter) is { } which && SendKeys.TryGetValue(which, out var codes)) screen.Press(codes); };
        Actions.AddAction(keys);
        actions["keys"] = keys;
        systemKeys = Gio.SimpleAction.NewStateful("system-keys", null, GLib.Variant.NewBoolean(false));
        systemKeys.OnChangeState += (_, args) => SetSystemKeys(args.Value?.GetBoolean() == true);
        Actions.AddAction(systemKeys);
        actions["system-keys"] = systemKeys;
        Menu = BuildMenu();

        GLib.Functions.TimeoutAddSeconds(0, 5, () => { CheckSlowStop(); return !closed; });
        Update(entry);
    }

    public Gtk.Widget Widget => frame;
    public Machine Machine => entry.Machine;
    /// <summary>False when the machine shows in another program's window.</summary>
    public bool HasScreen => !Words.HasOwnWindow(Machine.Guest);
    public Gio.SimpleActionGroup Actions { get; }
    public Gio.Menu Menu { get; }
    public string Subtitle => entry.State is EntryState.Running ? Words.Version(Machine) : Words.State(entry);
    public event Action<bool>? KeyboardChanged;
    public event Action? KeyboardReleased;

    void Add(string name, Action run)
    {
        var action = Gio.SimpleAction.New(name, null);
        action.OnActivate += (_, _) => run();
        Actions.AddAction(action);
        actions[name] = action;
    }

    // MARK: Bars and menu

    /// <summary>
    /// Under the screen: a phone's own buttons, where a phone has them. In a narrow window the switches come here too, because
    /// the header bar has no room for them.
    /// </summary>
    Gtk.Widget BuildBar()
    {
        var bar = Gtk.CenterBox.New();
        bar.AddCssClass("toolbar");
        foreach (var name in Words.Switches(Machine.Guest)) narrowSwitches.Append(MainWindow.SwitchButton(name));
        bar.StartWidget = narrowSwitches;
        if (Machine.IsAndroid)
        {
            var keys = Gtk.Box.New(Gtk.Orientation.Horizontal, 6);
            foreach (var (name, icon, code) in PhoneKeys)
            {
                var button = Ui.IconButton(icon, name, flat: true);
                button.FocusOnClick = false;
                button.OnClicked += (_, _) => screen.Press(code);
                keys.Append(button);
            }
            bar.CenterWidget = keys;
        }
        narrowFullScreen.FocusOnClick = false;
        bar.EndWidget = narrowFullScreen;
        return bar;
    }

    bool narrow, barsShown = true;

    public void ShowBar(bool isNarrow, bool shown)
    {
        (narrow, barsShown) = (isNarrow, shown);
        narrowSwitches.Visible = narrow;
        narrowFullScreen.Visible = narrow && HasScreen && !Machine.IsPhone;   // a phone's buttons need the room; its menu has Full Screen
        frame.RevealBottomBars = barsShown && (narrow || (Machine.IsAndroid && stack.VisibleChildName == "screen"));
    }

    Gio.Menu BuildMenu()
    {
        var menu = Gio.Menu.New();
        void Section(params (string Label, string Action)[] items)
        {
            var section = Gio.Menu.New();
            foreach (var (label, action) in items)
            {
                var item = Gio.MenuItem.New(label, action);
                item.SetAttributeValue("hidden-when", GLib.Variant.NewString("action-disabled"));
                section.AppendItem(item);
            }
            menu.AppendSection(null, section);
        }
        Section(("_Start", "machine.start"));
        if (HasScreen && !Machine.IsPhone)
        {
            var keys = Gio.Menu.New();
            keys.AppendItem(Ui.Item(Machine.IsWindows ? "_Windows Key" : "_Super", "machine.keys", "super"));
            keys.AppendItem(Ui.Item("_Alt+Tab", "machine.keys", "alt-tab"));
            keys.AppendItem(Ui.Item("_Ctrl+Alt+Delete", "machine.keys", "ctrl-alt-delete"));
            if (Machine.IsWindows) keys.AppendItem(Ui.Item("Ctrl+Shift+_Esc", "machine.keys", "ctrl-shift-esc"));
            keys.AppendItem(Ui.Item("_F11", "machine.keys", "f11"));
            var section = Gio.Menu.New();
            section.AppendSubmenu("Send _Keys", keys);
            menu.AppendSection(null, section);
            Section(("Send S_ystem Shortcuts", "machine.system-keys"));
        }
        if (HasScreen) Section(("Take Screensh_ot", "machine.screenshot"), ("F_ull Screen", "win.fullscreen"));
        Section(("Shut _Down…", "machine.shut-down"), ("_Turn Off…", "machine.turn-off"));
        Section(("S_ettings", "machine.settings"));
        return menu;
    }

    // MARK: State

    public void Update(LibraryEntry now)
    {
        var was = entry.State;
        entry = now;
        if (now.State == EntryState.Starting) problem = null;
        if (now.State != EntryState.Stopping) { stoppingSince = null; slow.Revealed = false; } else stoppingSince ??= DateTime.UtcNow;
        var next = now.State == EntryState.RunningElsewhere ? null : services.Library.Running(Machine.Name);
        if (!ReferenceEquals(next, running))
        {
            if (running is not null) running.Changed -= RunningChanged;
            running = next;
            if (running is not null) running.Changed += RunningChanged;
        }
        if (was != EntryState.Starting && now.State == EntryState.Starting) wantsKeyboard = true;
        foreach (var name in Words.Switches(Machine.Guest)) actions[name].SetState(GLib.Variant.NewBoolean(services.Switches.IsOn(Machine, name)));
        ShowState();
    }

    void RunningChanged() => Ui.Post(ShowState);

    void ShowState()
    {
        if (closed) return;
        var on = entry.State is EntryState.Running or EntryState.Stopping;
        screen.Show(running?.Screen, Words.Title(Machine));
        var picture = running?.Screen is not null && entry.State is EntryState.Running or EntryState.Stopping && running?.Screen is not null;
        actions["start"].SetEnabled(entry.State == EntryState.Stopped && Machine.Installed);
        actions["shut-down"].SetEnabled(entry.State is EntryState.Running or EntryState.RunningElsewhere);
        actions["turn-off"].SetEnabled(entry.State is EntryState.Running or EntryState.Starting or EntryState.Stopping);
        foreach (var name in new[] { "screenshot", "keys", "system-keys" }) actions[name].SetEnabled(on && picture);

        off.IconName = problem is null ? Words.Icon(Machine.Guest) : "dialog-warning-symbolic";
        off.Title = GLib.Functions.MarkupEscapeText(problem is null ? Words.Title(Machine) : $"“{Words.Title(Machine)}” Didn't Start", -1);
        start.Visible = entry.State == EntryState.Stopped && Machine.Installed;
        start.Label = problem is null ? "_Start" : "_Try Again";
        off.Description = GLib.Functions.MarkupEscapeText(problem ?? (entry.State == EntryState.RunningElsewhere
            ? "It was started from the command line. Shut it down to start it here." : entry.State == EntryState.Stopped && Machine.Installed ? $"{(Words.Version(Machine) == Words.Title(Machine) ? "" : Words.Version(Machine) + "\n")}{Machine.Cpu} cores, {Machine.MemoryGiB} GB memory{(Machine.Guest == GuestOS.IOS ? "" : $", {Machine.DiskGiB} GB storage")}" : Words.State(entry)), -1);
        starting.Title = GLib.Functions.MarkupEscapeText(entry.State == EntryState.Stopping ? $"Shutting Down “{Words.Title(Machine)}”" : $"Starting “{Words.Title(Machine)}”", -1);
        starting.Description = entry.State == EntryState.Stopping ? "" : !HasScreen ? $"It opens in {Words.Tool(Machine.Guest)}'s own window" : Machine.IsPhone ? "The phone's screen appears here" : "Its screen appears here";

        if (!HasScreen)
        {
            off.Description += "\n" + AppleWords.Experimental;
            starting.Description = $"{starting.Description}\n{AppleWords.Experimental}".TrimStart('\n');
            elsewhere.Title = GLib.Functions.MarkupEscapeText(Words.Title(Machine), -1);
            elsewhere.Description = $"{Words.State(entry)}\n{AppleWords.OwnWindow(Words.Tool(Machine.Guest))}\n{AppleWords.Experimental}";
            var lines = services.Apple.ToDo(Machine, running);
            var pending = services.Apple.InstallPending(Machine);
            foreach (var list in toDo) list.Show(lines, pending);
        }

        stack.VisibleChildName = picture ? "screen" : !HasScreen && entry.State == EntryState.Running ? "window" : entry.State is EntryState.Starting or EntryState.Running or EntryState.Stopping ? "starting" : "off";
        ShowBar(narrow, barsShown);
        if (picture && wantsKeyboard) { wantsKeyboard = false; TakeKeyboard(); }
    }

    /// <summary>Under a status without a screen: its buttons, and what is left to do in macOS.</summary>
    Gtk.Widget UnderStatus(Gtk.Widget buttons)
    {
        var list = new ToDoList(FinishInstall);
        toDo.Add(list);
        var box = Gtk.Box.New(Gtk.Orientation.Vertical, 24);
        box.Append(buttons);
        var clamp = Adw.Clamp.New();
        clamp.MaximumSize = 600;
        clamp.Child = list.Widget;
        box.Append(clamp);
        return box;
    }

    /// <summary>The tool takes the installer out, and this can't be put back from here: so it asks first.</summary>
    async void FinishInstall()
    {
        var tool = Words.Tool(Machine.Guest);
        var ask = Ui.Question("Is macOS Installed?", $"{tool} then takes Apple's installer out of “{Words.Title(Machine)}”. Do this only after you have seen the macOS desktop.", "macOS _Is Installed", Adw.ResponseAppearance.Suggested, byReturn: false);
        foreach (var list in toDo) list.Busy = true;   // from here on: a second click would ask again
        try
        {
            if (await Ui.AskAsync(window.Window, ask) != "act") return;
            window.Toast($"{tool} says: {await services.Apple.FinishInstallAsync(Machine.Name)}");
        }
        catch (Exception error) { window.Toast(Ui.Say(error)); }
        finally { foreach (var list in toDo) list.Busy = false; ShowState(); }
    }

    /// <summary>The keyboard goes to the screen, or to Start when it is off.</summary>
    public void TakeKeyboard()
    {
        if (!frame.GetMapped()) { GLib.Functions.IdleAdd(200, () => { if (!closed && frame.GetMapped()) TakeKeyboard(); return false; }); return; }
        if (stack.VisibleChildName == "screen") screen.TakeKeyboard(); else if (start.Visible) start.GrabFocus();
    }

    void Start() { problem = null; window.Start(Machine.Name); }

    public void Failed(Exception error) { problem = Ui.Say(error); ShowState(); }

    /// <summary>
    /// Asked to shut down a minute ago and still on: it may be finishing an update or asking something. The banner says so and
    /// stays until it has stopped; it never interrupts.
    /// </summary>
    void CheckSlowStop()
    {
        if (closed || stoppingSince is not { } since || DateTime.UtcNow - since < TimeSpan.FromMinutes(1)) return;
        slow.Title = Machine.IsWindows
            ? "It hasn't shut down. Windows may be finishing an update, or asking something. Turning it off loses anything unsaved."
            : "It hasn't shut down. It may be asking something. Turning it off loses anything unsaved.";
        slow.Revealed = true;
    }

    public void Close()
    {
        closed = true;
        if (running is not null) running.Changed -= RunningChanged;
        screen.Show(null, "");
    }

    // MARK: Switches

    void AddSwitch(string name)
    {
        var action = Gio.SimpleAction.NewStateful(name, null, GLib.Variant.NewBoolean(services.Switches.IsOn(Machine, name)));
        action.OnChangeState += (_, args) => Switch(name, args.Value?.GetBoolean() == true);
        Actions.AddAction(action);
        actions[name] = action;
    }

    async void Switch(string name, bool on)
    {
        actions[name].SetState(GLib.Variant.NewBoolean(on));
        await ApplySwitch(services, window, Machine, name, on);
    }

    /// <summary>Changes a switch, and says so when it can't work at once. Preferences does the same thing.</summary>
    public static async Task ApplySwitch(AppServices services, MainWindow window, Machine machine, string name, bool on)
    {
        var words = Words.Switch(name).Title;
        try { if (await services.SetSwitch(machine, name, on) is { } note) window.Toast($"{words} is {(on ? "on" : "off")}. {note.TrimEnd('.')}"); }
        catch (Exception error) { window.Toast($"{words}: {Ui.Say(error)}"); services.Library.Refresh(); }
    }

    // MARK: Screenshot and system shortcuts

    async void Screenshot()
    {
        if (running?.Screen is not { } from) return;
        try
        {
            var png = await ScreenView.PictureAsync(from);
            var pictures = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
            if (string.IsNullOrEmpty(pictures)) pictures = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var folder = Path.Combine(pictures, "Screenshots");   // where GNOME's own go
            var title = string.Concat(Words.Title(Machine).Select(c => c is '/' or '\0' ? '-' : c));
            var path = Path.Combine(folder, $"{title} {DateTime.Now:yyyy-MM-dd HH-mm-ss}.png");
            await Task.Run(() => { Directory.CreateDirectory(folder); File.WriteAllBytes(path, png); });
            window.ScreenshotSaved(path);
        }
        catch (Exception error) { window.Toast(Ui.Say(error)); }
    }

    /// <summary>
    /// Super, Alt+Tab and the like belong to the desktop and never reach an app. With this on, GNOME hands them over; it asks
    /// the person itself, once, which is why this is a choice and not the default.
    /// </summary>
    void SetSystemKeys(bool on)
    {
        if (window.Window.GetSurface() is not { } surface) return;
        systemKeys.SetState(GLib.Variant.NewBoolean(on));
        var handle = surface.Handle.DangerousGetHandle();
        if (on) gdk_toplevel_inhibit_system_shortcuts(handle, 0); else gdk_toplevel_restore_system_shortcuts(handle);
        if (on) screen.TakeKeyboard();
    }

    // The window's surface comes back as a plain Gdk.Surface, which Gir.Core won't treat as a Gdk.Toplevel.
    [System.Runtime.InteropServices.DllImport("libgtk-4.so.1")] static extern void gdk_toplevel_inhibit_system_shortcuts(nint toplevel, nint pressed);
    [System.Runtime.InteropServices.DllImport("libgtk-4.so.1")] static extern void gdk_toplevel_restore_system_shortcuts(nint toplevel);
}

/// <summary>What the person has to do inside macOS, line by line, and the button for when Apple's installer is done.</summary>
sealed class ToDoList
{
    readonly Adw.PreferencesGroup group = Adw.PreferencesGroup.New();
    readonly List<Adw.ActionRow> rows = [];
    readonly Gtk.Button done;
    IReadOnlyList<string> shown = [];

    public ToDoList(Action finished)
    {
        done = Ui.TextButton("macOS _is installed", finished);
        done.Valign = Gtk.Align.Center;
        group.Title = "To Do in macOS";
        group.HeaderSuffix = done;
        Widget = group;
        group.Visible = false;
    }

    public Gtk.Widget Widget { get; }
    public bool Busy { set => done.Sensitive = !value; }

    public void Show(IReadOnlyList<string> lines, bool pending)
    {
        done.Visible = pending;
        group.Visible = lines.Count > 0;
        if (shown.SequenceEqual(lines)) return;
        shown = lines;
        foreach (var row in rows) group.Remove(row);
        rows.Clear();
        foreach (var line in lines)
        {
            var row = Adw.ActionRow.New();
            row.UseMarkup = false;
            row.Title = line;
            row.TitleLines = 0;
            row.TitleSelectable = true;   // some of them are commands
            group.Add(row);
            rows.Add(row);
        }
    }
}
