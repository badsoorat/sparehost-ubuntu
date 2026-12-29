using Sparehost.Engine;

namespace Sparehost.App;

/// <summary>
/// The one window. Home (the library) is the pinned first tab and each open machine is a tab after it, as in the Mac app; the
/// tab bar shows only while a machine is open. The header bar shows what fits the tab in front.
/// </summary>
public sealed class MainWindow
{
    readonly Adw.ApplicationWindow window;
    readonly AppServices services;
    readonly Action<bool> giveShortcuts;
    readonly Adw.TabView tabs = Adw.TabView.New();
    readonly Adw.TabBar tabBar = Adw.TabBar.New();
    readonly Adw.ToolbarView frame = Adw.ToolbarView.New();
    readonly Adw.ToastOverlay toasts = Adw.ToastOverlay.New();
    readonly Adw.WindowTitle title = Adw.WindowTitle.New("Virtual Machines", "");
    readonly Gtk.Box switches = Gtk.Box.New(Gtk.Orientation.Horizontal, 6);
    readonly Gtk.Button fullScreen = Ui.IconButton("view-fullscreen-symbolic", "Full Screen", "win.fullscreen");
    readonly Gtk.MenuButton machineMenu = Gtk.MenuButton.New();
    readonly HomePage home;
    readonly Adw.TabPage homeTab;
    readonly Dictionary<string, (MachinePage Page, Adw.TabPage Tab)> open = [];
    /// <summary>Tabs that go when their machine has stopped.</summary>
    readonly HashSet<string> closing = [];
    HashSet<string> settingUp = [];
    readonly Gtk.Button add = Ui.IconButton("list-add-symbolic", "New Virtual Machine…", "win.new");
    bool narrow, saidHowToLeave, refreshing;
    /// <summary>Closing the window: a question about it is open; the machines were asked to shut down; they are off.</summary>
    bool asking, leaving, quitting;
    Adw.AlertDialog? waiting;

    public MainWindow(Adw.Application app, AppServices services, Action<bool> giveShortcuts)
    {
        (this.services, this.giveShortcuts) = (services, giveShortcuts);
        window = Adw.ApplicationWindow.New(app);
        window.Title = "Sparehost";
        window.IconName = SparehostApplication.Id;
        window.WidthRequest = 360;
        window.HeightRequest = 294;
        var size = services.Demo?.Size is { } given ? new WindowMemory(given.Width, given.Height, false) : WindowMemory.Load();
        window.SetDefaultSize(size.Width, size.Height);
        if (size.Maximized) window.Maximize();

        home = new HomePage(services, this);
        homeTab = tabs.AppendPinned(home.Widget);
        homeTab.Title = "Home";
        homeTab.Icon = Gio.ThemedIcon.New("go-home-symbolic");
        tabBar.View = tabs;
        tabBar.Autohide = false;   // it would always show because of the pinned Home; UpdateBars decides instead

        AddActions();
        frame.AddTopBar(BuildHeader());
        frame.AddTopBar(tabBar);
        frame.Content = tabs;
        toasts.Child = frame;
        window.Content = toasts;

        var small = Adw.Breakpoint.New(Adw.BreakpointCondition.Parse("max-width: 600sp"));
        small.OnApply += (_, _) => { narrow = true; UpdateBars(); };
        small.OnUnapply += (_, _) => { narrow = false; UpdateBars(); };
        window.AddBreakpoint(small);

        tabs.OnClosePage += (_, args) => { CloseTab(args.Page); return true; };
        tabs.OnNotify += (_, args) => { if (args.Pspec.GetName() is "selected-page" or "n-pages") { UpdateBars(); GiveKeyboard(); } };
        tabs.MenuModel = TabMenu();
        tabs.OnSetupMenu += (_, args) => menuTab = args.Page;
        window.OnNotify += (_, args) => { if (args.Pspec.GetName() == "fullscreened") FullScreenChanged(); };
        window.OnCloseRequest += (_, _) => !MayClose();
        AddEdgeReveal();

        services.Library.Changed += () => Ui.Post(RefreshSoon);
        Refresh();
        UpdateBars();
        if (services.Demo?.Show is { } place) GLib.Functions.TimeoutAdd(0, 400, () => { Go(place); return false; });
    }

    public Gtk.Window Window => window;
    public void Present() => window.Present();
    public void Close() => window.Close();
    public void Toast(string text) => toasts.AddToast(Plain(text));
    
    static Adw.Toast Plain(string text)
    {
        var toast = Adw.Toast.New(text);
        toast.UseMarkup = false;
        // A toast cuts its own text off at one line; in a narrow window a long one needs two.
        var words = Ui.Label(text, "heading");
        words.Wrap = true;
        words.Lines = 2;
        words.Ellipsize = Pango.EllipsizeMode.End;
        words.Xalign = 0;
        toast.CustomTitle = words;
        return toast;
    }


    // MARK: Header bar

    Gtk.Widget BuildHeader()
    {
        var header = Adw.HeaderBar.New();
        header.TitleWidget = title;
        header.PackStart(add);
        switches.MarginStart = 6;   // apart from New: these belong to the machine
        foreach (var name in Words.Switches(GuestOS.Android)) switches.Append(SwitchButton(name));
        header.PackStart(switches);

        var menu = Gio.Menu.New();
        var make = Gio.Menu.New();
        make.Append("_New Virtual Machine…", "win.new");
        menu.AppendSection(null, make);
        var usual = Gio.Menu.New();
        usual.Append("_Preferences", "win.preferences");
        usual.Append("_Keyboard Shortcuts", "win.shortcuts");
        usual.Append("_About Sparehost", "win.about");
        menu.AppendSection(null, usual);
        var main = Gtk.MenuButton.New();
        main.IconName = "open-menu-symbolic";
        main.TooltipText = "Main Menu";
        main.Primary = true;   // F10
        main.MenuModel = menu;
        Ui.Name(main, "Main Menu");
        header.PackEnd(main);

        machineMenu.IconName = "view-more-symbolic";
        machineMenu.TooltipText = "Virtual Machine Menu";
        Ui.Name(machineMenu, "Virtual Machine Menu");
        header.PackEnd(machineMenu);
        fullScreen.FocusOnClick = false;
        header.PackEnd(fullScreen);
        return header;
    }

    /// <summary>A switch of the machine in front. The state lives in its action, so the header, the bottom bar and Preferences agree.</summary>
    internal static Gtk.ToggleButton SwitchButton(string name)
    {
        var (words, icon) = Words.Switch(name);
        var button = Gtk.ToggleButton.New();
        button.IconName = icon;
        button.TooltipText = words;
        button.ActionName = "machine." + name;
        button.FocusOnClick = false;   // typing goes on in the machine
        button.Name = name;
        Ui.Name(button, words);
        return button;
    }

    static bool Same(Adw.TabPage? a, Adw.TabPage? b) => a is not null && b is not null && a.Handle.DangerousGetHandle() == b.Handle.DangerousGetHandle();

    MachinePage? Front
    {
        get
        {
            var selected = tabs.SelectedPage;
            return open.Values.FirstOrDefault(o => Same(o.Tab, selected)).Page;
        }
    }

    /// <summary>Fits the bars to the tab in front, the window's width and full screen.</summary>
    void UpdateBars()
    {
        var front = Front;
        tabBar.Visible = tabs.NPages > 1;
        window.InsertActionGroup("machine", front?.Actions);
        var os = front?.Machine.Guest;
        for (var child = switches.GetFirstChild(); child is not null; child = child.GetNextSibling())
            child.Visible = os is { } system && Words.Switches(system).Contains(child.Name);
        // A narrow window has room for the machine's name or this button, and the main menu has it too.
        add.Visible = front is null || !narrow;
        switches.Visible = front is not null && !narrow;
        fullScreen.Visible = front is { HasScreen: true } && !narrow;
        machineMenu.Visible = front is not null;
        if (front is not null) machineMenu.MenuModel = front.Menu;
        foreach (var (page, _) in open.Values) page.ShowBar(narrow, !window.IsFullscreen() || services.Settings.KeepToolbarInFullScreen);
        UpdateTitle();
    }

    /// <summary>A machine's tab that comes to the front gets the keyboard; Home gives it back to the app.</summary>
    void GiveKeyboard()
    {
        if (Front is { } front) front.TakeKeyboard();
        else { giveShortcuts(true); tabs.Shortcuts = Adw.TabViewShortcuts.AllShortcuts; }
    }

    void UpdateTitle()
    {
        if (Front is { } page)
        {
            title.Title = Words.Title(page.Machine);
            title.Subtitle = page.Subtitle;
            window.Title = $"{Words.Title(page.Machine)} – Sparehost";
        }
        else
        {
            var entries = services.Library.Entries;
            var running = entries.Count(e => e.State is EntryState.Running or EntryState.RunningElsewhere);
            title.Title = "Virtual Machines";
            title.Subtitle = entries.Count == 0 ? "" : narrow ? (running > 0 ? $"{running} running" : "") : $"{entries.Count} {(entries.Count == 1 ? "virtual machine" : "virtual machines")}{(running > 0 ? $" · {running} running" : "")}";
            window.Title = "Sparehost";
        }
    }

    // MARK: Actions

    void AddActions()
    {
        void Add(string name, Action run)
        {
            var action = Gio.SimpleAction.New(name, null);
            action.OnActivate += (_, _) => run();
            window.AddAction(action);
        }
        Add("new", () => New(null));
        Add("preferences", () => new PreferencesDialog(services, this).Present(window));
        Add("shortcuts", () => Dialogs.Shortcuts(window));
        Add("about", () => Dialogs.About(window, services));
        Add("fullscreen", () => { if (window.IsFullscreen()) window.Unfullscreen(); else if (Front is { HasScreen: true }) window.Fullscreen(); });
        Add("close-tab", () => { if (Front is null) window.Close(); else tabs.ClosePage(tabs.SelectedPage!); });
        Add("close-this-tab", () => { if ((menuTab ?? tabs.SelectedPage) is { } page) tabs.ClosePage(page); });
    }

    Adw.TabPage? menuTab;

    static Gio.Menu TabMenu()
    {
        var menu = Gio.Menu.New();
        menu.Append("_Close", "win.close-this-tab");
        return menu;
    }

    public void New(GuestOS? system) => new NewMachineDialog(services, this, system).Present(window);

    public void OpenSettings(string name) => new PreferencesDialog(services, this, name).Present(window);

    // MARK: Machines

    public LibraryEntry? Entry(string name) => services.Library.Entries.FirstOrDefault(e => e.Machine.Name == name);

    /// <summary>Shows a machine's tab, making it if it has none.</summary>
    public void Open(string name, bool toFront = true)
    {
        if (Entry(name) is not { } entry) return;
        if (!open.TryGetValue(name, out var there))
        {
            var page = new MachinePage(services, this, entry);
            var tab = tabs.Append(page.Widget);
            tab.Icon = Gio.ThemedIcon.New(Words.Icon(entry.Machine.Guest));
            page.KeyboardChanged += KeyboardChanged;
            page.KeyboardReleased += () => machineMenu.GrabFocus();
            open[name] = there = (page, tab);
            UpdateTab(name);
        }
        if (toFront) tabs.SelectedPage = there.Tab;
    }

    public void GoHome() => tabs.SelectedPage = homeTab;

    /// <summary>While a machine's screen has the keyboard every key goes to it; Ctrl+Alt gives it back (GNOME Boxes does the same).</summary>
    void KeyboardChanged(bool toMachine)
    {
        giveShortcuts(!toMachine);
        tabs.Shortcuts = toMachine ? Adw.TabViewShortcuts.None : Adw.TabViewShortcuts.AllShortcuts;
        if (!toMachine || saidHowToLeave) return;
        saidHowToLeave = true;
        Toast("Press Ctrl+Alt to take the keyboard back");
    }

    public async void Start(string name, bool toFront = true)
    {
        Open(name, toFront);
        try { await services.Library.StartAsync(name); }
        catch (OperationCanceledException) { }
        catch (Exception error) { if (open.TryGetValue(name, out var o)) o.Page.Failed(error); else Toast(Ui.Say(error)); }
    }

    /// <summary>Asks, unless the person said not to, then shuts it down. Its tab stays unless it is being closed.</summary>
    public async void ShutDown(string name, bool thenClose = false)
    {
        if (Entry(name) is not { } entry) return;
        if (services.Settings.AskBeforeClosingTab && !await ConfirmShutDown(entry)) return;
        if (thenClose) closing.Add(name);
        try { await services.Library.StopAsync(name); }
        catch (Exception error)
        {
            closing.Remove(name);
            var dialog = Ui.Question($"“{Words.Title(entry.Machine)}” Can't Be Asked to Shut Down Now", $"It may still be starting. Turning it off loses anything unsaved inside it.\n({Ui.Say(error)})", "_Turn Off", Adw.ResponseAppearance.Destructive);
            if (await Ui.AskAsync(window, dialog) == "act") { if (thenClose) closing.Add(name); await TurnOffNow(name); }
        }
    }

    static string AskedToShutDown(GuestOS os) => os switch
    {
        GuestOS.MacOS => $"{Words.Tool(os)} asks macOS to shut down, and turns it off if that takes more than 90 seconds. If macOS asks anything first, you'll see it in {Words.Tool(os)}'s own window.",
        GuestOS.IOS => $"It shuts down by itself, as from its own menu. {Words.Tool(os)}'s own window closes then.",
        _ => "It shuts down by itself, as from its own menu. If it asks anything first, you'll see it in its tab.",
    };

    async Task<bool> ConfirmShutDown(LibraryEntry entry)
    {
        var dialog = Ui.Question($"Shut Down “{Words.Title(entry.Machine)}”?", AskedToShutDown(entry.Machine.Guest), "_Shut Down", byReturn: false);
        var never = Gtk.CheckButton.NewWithMnemonic("_Don't ask again");
        never.Halign = Gtk.Align.Center;
        dialog.ExtraChild = never;
        if (await Ui.AskAsync(window, dialog) != "act") return false;
        if (never.Active) services.Settings.AskBeforeClosingTab = false;
        return true;
    }

    public async void TurnOff(string name)
    {
        if (Entry(name) is not { } entry) return;
        var dialog = Ui.Question($"Turn Off “{Words.Title(entry.Machine)}”?", "Like holding the power button: anything unsaved inside it is lost.", "_Turn Off", Adw.ResponseAppearance.Destructive);
        if (await Ui.AskAsync(window, dialog) == "act") await TurnOffNow(name);
    }

    async Task TurnOffNow(string name)
    {
        try { await services.Library.StopAsync(name, force: true); }
        catch (Exception error) { Toast(Ui.Say(error)); }
    }

    public async void Rename(string name)
    {
        if (Entry(name) is not { } entry) return;
        var row = Adw.EntryRow.New();
        row.Title = "Name";
        row.SetText(entry.Machine.DisplayName ?? "");
        row.ActivatesDefault = true;
        var list = Gtk.ListBox.New();
        list.AddCssClass("boxed-list");
        list.SelectionMode = Gtk.SelectionMode.None;
        list.Append(row);
        var dialog = Ui.Question($"Rename “{Words.Title(entry.Machine)}”", $"The name its tab shows. Leave it empty to show its system (“{Words.Unnamed(entry.Machine)}”).", "_Rename", Adw.ResponseAppearance.Suggested);
        dialog.ExtraChild = list;
        dialog.SetFocus(row);
        if (await Ui.AskAsync(window, dialog) != "act") return;
        SetName(name, row.GetText());
    }

    public void SetName(string name, string wanted)
    {
        try { services.Library.Rename(name, string.IsNullOrWhiteSpace(wanted) ? null : wanted.Trim()); }
        catch (Exception error) { Toast(Ui.Say(error)); }
    }

    public async void Delete(string name)
    {
        if (Entry(name) is not { } entry) return;
        var called = Words.Title(entry.Machine);
        var dialog = Ui.Question($"Delete “{called}”?", entry.Machine.Guest == GuestOS.IOS && !services.Apple.IsInside(entry.Machine)
            ? $"It is taken out of Sparehost. The phone itself stays in {Words.Tool(GuestOS.IOS)}, and you can link it again."
            : "Its disk and everything in it are deleted: its files, apps and settings. This can't be undone.", "_Delete", Adw.ResponseAppearance.Destructive);
        if (await Ui.AskAsync(window, dialog) != "act") return;
        try
        {
            await services.Library.DeleteAsync(name);
            Toast($"“{called}” deleted");
        }
        catch (Exception error) { Toast(Ui.Say(error)); }
    }

    // MARK: Tabs

    void CloseTab(Adw.TabPage tab)
    {
        var name = open.FirstOrDefault(o => Same(o.Value.Tab, tab)).Key;
        if (name is null) { tabs.ClosePageFinish(tab, false); return; }
        var state = Entry(name)?.State;
        if (state is EntryState.Running or EntryState.Starting && services.Library.Running(name) is not null)
        {
            // Closing a tab shuts its machine down, as on the Mac. The tab goes when the machine has stopped.
            tabs.ClosePageFinish(tab, false);
            ShutDown(name, thenClose: true);
            return;
        }
        if (state == EntryState.Stopping) { closing.Add(name); tabs.ClosePageFinish(tab, false); return; }
        open.Remove(name, out var gone);
        closing.Remove(name);
        gone.Page.Close();
        tabs.ClosePageFinish(tab, true);
    }

    void UpdateTab(string name)
    {
        if (Entry(name) is not { } entry || !open.TryGetValue(name, out var o)) return;
        o.Page.Update(entry);
        o.Tab.Title = Words.Title(entry.Machine);
        o.Tab.Tooltip = GLib.Functions.MarkupEscapeText($"{Words.Title(entry.Machine)}, {Words.State(entry)}", -1);
        o.Tab.Loading = entry.State is EntryState.Starting or EntryState.Stopping;
    }

    /// <summary>Many changes at once are drawn once.</summary>
    void RefreshSoon()
    {
        if (refreshing) return;
        refreshing = true;
        GLib.Functions.IdleAdd(200, () => { refreshing = false; Refresh(); return false; });
    }

    void Refresh()
    {
        var entries = services.Library.Entries;
        var setups = services.Library.Setups;
        home.Update(entries, setups);
        foreach (var name in open.Keys.ToList())
        {
            var entry = entries.FirstOrDefault(e => e.Machine.Name == name);
            if (entry is null || (closing.Contains(name) && entry.State == EntryState.Stopped)) tabs.ClosePage(open[name].Tab);
            else UpdateTab(name);
        }
        var now = setups.Select(s => s.Name).ToHashSet();
        foreach (var name in settingUp.Except(now))
            if (entries.FirstOrDefault(e => e.Machine.Name == name) is { Machine.Installed: true } made) Ready(made.Machine);
        settingUp = now;
        UpdateTitle();
        if (Front is { } front) machineMenu.MenuModel = front.Menu;
    }

    /// <summary>
    /// A machine that has just been made starts by itself. It took many minutes, so the person may be busy: its tab doesn't push
    /// away a machine they are using, and when they are in another app the desktop tells them.
    /// </summary>
    void Ready(Machine machine)
    {
        // These run in another program's window, and macOS still has to be installed by hand: the person starts them.
        var starts = !Words.HasOwnWindow(machine.Guest);
        var text = $"“{Words.Title(machine)}” is ready";
        if (!window.IsActive && window.Application is { } app)
        {
            var note = Gio.Notification.New(text);
            note.SetBody(starts ? "It is set up, and it is starting now" : machine.Guest == GuestOS.MacOS ? "Start it to install macOS in it" : "Start it when you want to use it");
            app.SendNotification("ready-" + machine.Name, note);
        }
        else Toast(text);
        if (starts) Start(machine.Name, toFront: Front is null); else Open(machine.Name, toFront: Front is null);
    }

    public void ScreenshotSaved(string path)
    {
        var toast = Plain("Screenshot saved in Pictures");
        toast.ButtonLabel = "Show in _Files";
        toast.OnButtonClicked += async (_, _) =>
        {
            try { await Gtk.FileLauncher.New(Gio.FileHelper.NewForPath(path)).OpenContainingFolderAsync(window); }
            catch (Exception error) { Toast(Ui.Say(error)); }
        };
        toasts.AddToast(toast);
    }

    // MARK: Full screen

    void FullScreenChanged()
    {
        var full = window.IsFullscreen();
        fullScreen.IconName = full ? "view-restore-symbolic" : "view-fullscreen-symbolic";
        fullScreen.TooltipText = full ? "Leave Full Screen" : "Full Screen";
        Ui.Name(fullScreen, fullScreen.TooltipText);
        var hide = full && !services.Settings.KeepToolbarInFullScreen;
        // Over the picture, so it doesn't jump each time the bars come and go.
        frame.ExtendContentToTopEdge = hide;
        frame.TopBarStyle = hide ? Adw.ToolbarStyle.Raised : Adw.ToolbarStyle.Flat;   // flat bars have no background of their own
        frame.RevealTopBars = !hide;
        UpdateBars();
    }

    /// <summary>In full screen the bars come back when the pointer touches the top edge, and go when it leaves them.</summary>
    void AddEdgeReveal()
    {
        var motion = Gtk.EventControllerMotion.New();
        motion.PropagationPhase = Gtk.PropagationPhase.Capture;
        motion.OnMotion += (_, args) =>
        {
            if (!window.IsFullscreen() || services.Settings.KeepToolbarInFullScreen) return;
            if (args.Y < 3) frame.RevealTopBars = true;
            else if (args.Y > frame.TopBarHeight + 24) frame.RevealTopBars = false;
        };
        frame.AddController(motion);
    }

    // MARK: Closing the window

    /// <summary>This app owns the machines it runs, so they shut down before it goes. Setups are their own processes and go on.</summary>
    bool MayClose()
    {
        if (services.Demo is null) { window.GetDefaultSize(out var width, out var height); new WindowMemory(width, height, window.IsMaximized()).Save(); }
        var on = services.Library.Entries.Where(e => services.Library.Running(e.Machine.Name) is not null).ToList();
        if (on.Count == 0 || quitting) return true;
        AskToQuit(on);
        return false;
    }

    /// <summary>
    /// Nothing is sent to a machine before the first question has its answer. After that there is no way back (a machine that is
    /// shutting down can't be told to stop doing so), so the second question only offers to wait or to turn off now.
    /// </summary>
    async void AskToQuit(List<LibraryEntry> on)
    {
        if (asking) return;
        asking = true;
        try
        {
            var what = on.Count == 1 ? $"“{Words.Title(on[0].Machine)}”" : $"{on.Count} Virtual Machines";
            if (!leaving)
            {
                var ask = Ui.Question($"Shut Down {what} and Quit?", on.Count == 1 ? "It is running. It shuts down by itself, as from its own menu, and then Sparehost quits." : "They are running. They shut down by themselves, as from their own menus, and then Sparehost quits.", "_Shut Down", byReturn: false);
                ask.SetResponseLabel("cancel", "_Keep Open");
                if (await Ui.AskAsync(window, ask) != "act") return;
                leaving = true;
                QuitWhenOff();
                if (quitting) return;   // they went off by themselves while the question was open
            }
            waiting = Adw.AlertDialog.New($"Shutting Down {what}", "Sparehost quits when that is done. Turning off now loses anything unsaved inside.");
            waiting.AddResponse("cancel", "_Wait");
            waiting.AddResponse("act", "_Turn Off Now");
            waiting.SetResponseAppearance("act", Adw.ResponseAppearance.Destructive);
            waiting.CloseResponse = "cancel";
            if (await Ui.AskAsync(window, waiting) == "act")
                await Task.WhenAll(on.Select(e => services.Library.StopAsync(e.Machine.Name, force: true)));
        }
        catch (Exception error) { Toast(Ui.Say(error)); }
        finally { asking = false; waiting = null; }
    }

    /// <summary>Shuts down what is on, also a machine that was started meanwhile, and closes the window.</summary>
    async void QuitWhenOff()
    {
        try
        {
            while (services.Library.Entries.Where(e => services.Library.Running(e.Machine.Name) is not null).ToList() is { Count: > 0 } on)
                await Task.WhenAll(on.Select(e => services.Library.StopAsync(e.Machine.Name)));
            quitting = true;
        }
        catch (Exception error) { leaving = false; Toast(Ui.Say(error)); }
        waiting?.ForceClose();
        if (quitting) window.Close();
    }

    // MARK: Demo

    void Go(string place)
    {
        var parts = place.Split(':', 2);
        var rest = parts.Length > 1 ? parts[1] : "";
        switch (parts[0])
        {
            case "machine": Open(rest); break;
            case "settings": OpenSettings(rest); break;
            case "new": New(GuestOSWords.Parse(rest)); break;
            case "delete": Delete(rest); break;
            case "rename": Rename(rest); break;
            case "shutdown": Open(rest); ShutDown(rest); break;
            case "preferences": new PreferencesDialog(services, this).Present(window); break;
            case "machines": new PreferencesDialog(services, this, "").Present(window); break;
            case "about": Dialogs.About(window, services); break;
            case "shortcuts": Dialogs.Shortcuts(window); break;
        }
    }
}
