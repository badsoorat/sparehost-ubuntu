using Sparehost.Engine;

namespace Sparehost.App;

/// <summary>Home: every machine as a card in a grid that fits any width, or an invitation when there is none.</summary>
public sealed class HomePage
{
    readonly AppServices services;
    readonly MainWindow window;
    readonly Gtk.Stack stack = Gtk.Stack.New();
    readonly Gtk.FlowBox grid = Gtk.FlowBox.New();
    readonly Dictionary<string, Card> cards = [];
    List<string> order = [];

    public HomePage(AppServices services, MainWindow window)
    {
        (this.services, this.window) = (services, window);
        var empty = Adw.StatusPage.New();
        empty.IconName = SparehostApplication.Id;
        empty.Title = "Create a Virtual Machine";
        string[] can = [.. new[] { (GuestOS.Ubuntu, "Ubuntu"), (GuestOS.Windows, "Windows"), (GuestOS.Android, "an Android phone") }.Where(k => services.Unavailable(k.Item1) is null).Select(k => k.Item2)];
        empty.Description = $"Run {(can.Length < 2 ? string.Concat(can) : string.Join(", ", can[..^1]) + " or " + can[^1])} on this computer, in a tab of its own";
        var make = Ui.TextButton("_New Virtual Machine…", () => window.New(null), "pill", "suggested-action");
        make.Halign = Gtk.Align.Center;
        empty.Child = make;

        grid.SelectionMode = Gtk.SelectionMode.None;
        grid.Homogeneous = true;
        grid.MinChildrenPerLine = 1;
        grid.MaxChildrenPerLine = 5;
        grid.ColumnSpacing = grid.RowSpacing = 18;
        grid.Valign = Gtk.Align.Start;
        grid.MarginTop = 12;
        grid.MarginBottom = 24;
        grid.MarginStart = grid.MarginEnd = 18;
        grid.OnChildActivated += (_, args) => cards.Values.FirstOrDefault(c => c.Widget.Handle.DangerousGetHandle() == args.Child.Handle.DangerousGetHandle())?.Activate();
        Ui.Name(grid, "Virtual Machines");
        var clamp = Adw.Clamp.New();
        clamp.MaximumSize = 1400;
        clamp.TighteningThreshold = 1100;
        clamp.Child = grid;
        var scroll = Gtk.ScrolledWindow.New();
        scroll.HscrollbarPolicy = Gtk.PolicyType.Never;
        scroll.Child = clamp;

        stack.AddNamed(empty, "empty");
        stack.AddNamed(scroll, "grid");
        // Pictures of running machines, now and then: Home is a glance, not a second screen.
        GLib.Functions.TimeoutAddSeconds(0, 2, () => { if (stack.GetMapped()) TakePictures(); return true; });
        stack.OnMap += (_, _) => TakePictures();
    }

    public Gtk.Widget Widget => stack;

    void TakePictures()
    {
        foreach (var card in cards.Values.OfType<MachineCard>()) card.TakePicture(services.Library.Running(card.Name)?.Screen);
    }

    public void Update(IReadOnlyList<LibraryEntry> entries, IReadOnlyList<ISetupJob> setups)
    {
        // A setup that runs or failed shows as one card, whether or not its machine is in the folder already.
        var jobs = setups.ToDictionary(s => s.Name);
        var names = services.InOrder(entries).Select(e => e.Machine.Name).Where(name => !jobs.ContainsKey(name)).Concat(jobs.Keys).ToList();
        foreach (var name in cards.Keys.ToList())
            if (!names.Contains(name) || cards[name] is SetupCard != jobs.ContainsKey(name) || cards[name] is SetupCard old && !old.Shows(jobs[name])) { grid.Remove(cards[name].Widget); cards[name].Close(); cards.Remove(name); order.Remove(name); }
        foreach (var entry in entries.Where(e => !jobs.ContainsKey(e.Machine.Name)))
        {
            if (!cards.TryGetValue(entry.Machine.Name, out var card)) cards[entry.Machine.Name] = card = new MachineCard(entry, services, window);
            ((MachineCard)card).Update(entry);
        }
        foreach (var job in setups)
            if (!cards.ContainsKey(job.Name)) cards[job.Name] = new SetupCard(job, services, window);
        if (!order.SequenceEqual(names))
        {
            // Cards that stay where they are aren't touched, so the keyboard stays on its card.
            for (var i = 0; i < names.Count; i++)
            {
                if (i < order.Count && order[i] == names[i]) continue;
                if (order.Remove(names[i])) grid.Remove(cards[names[i]].Widget);
                grid.Insert(cards[names[i]].Widget, i);
                order.Insert(i, names[i]);
            }
        }
        stack.VisibleChildName = names.Count == 0 ? "empty" : "grid";
    }
}

/// <summary>One card: a picture on top, the name and state under it, and what can be done with it at the end.</summary>
public abstract class Card
{
    public Gtk.FlowBoxChild Widget { get; } = Gtk.FlowBoxChild.New();
    protected Gtk.Overlay Top { get; } = Gtk.Overlay.New();
    protected Gtk.Label Title { get; } = Ui.Label("", "heading");
    protected Gtk.Label Line { get; } = Ui.Label("", "caption", "dim-label");
    protected Gtk.Box Buttons { get; } = Gtk.Box.New(Gtk.Orientation.Horizontal, 0);

    protected Card()
    {
        Top.HeightRequest = 160;
        Top.AddCssClass("machine-picture");
        Top.Overflow = Gtk.Overflow.Hidden;
        foreach (var label in new[] { Title, Line })
        {
            label.Xalign = 0;
            label.Ellipsize = Pango.EllipsizeMode.End;
            label.MaxWidthChars = 20;   // a long name must not make every card in the grid wider
        }
        var words = Gtk.Box.New(Gtk.Orientation.Vertical, 3);
        words.Hexpand = true;
        words.Valign = Gtk.Align.Center;
        words.Append(Title);
        words.Append(Line);
        Buttons.Valign = Gtk.Align.Center;
        var under = Gtk.Box.New(Gtk.Orientation.Horizontal, 6);
        under.MarginTop = under.MarginBottom = 9;
        under.MarginStart = 12;
        under.MarginEnd = 6;
        under.Append(words);
        under.Append(Buttons);
        var card = Gtk.Box.New(Gtk.Orientation.Vertical, 0);
        card.AddCssClass("card");
        card.WidthRequest = 252;
        card.Append(Top);
        card.Append(under);
        Widget.AddCssClass("machine");
        Widget.SetChild(card);
        Widget.Valign = Gtk.Align.Start;
        CardBox = card;
    }

    protected Gtk.Box CardBox { get; }
    public abstract void Activate();
    public virtual void Close() { }
}

public sealed class MachineCard : Card
{
    readonly MainWindow window;
    readonly Gtk.Picture picture = Gtk.Picture.New();
    readonly Gtk.Image icon;
    readonly Gtk.Button start, stop;
    readonly Gtk.MenuButton more;
    readonly Dictionary<string, Gio.SimpleAction> actions = [];
    Gdk.Texture? shown;
    LibraryEntry entry;
    bool taking;

    public MachineCard(LibraryEntry entry, AppServices services, MainWindow window)
    {
        (this.entry, this.window) = (entry, window);
        icon = Ui.Icon(Words.Icon(entry.Machine.Guest), 64, "dim-label");
        picture.ContentFit = entry.Machine.IsPhone ? Gtk.ContentFit.Contain : Gtk.ContentFit.Cover;
        picture.CanShrink = true;
        picture.AccessibleRole = Gtk.AccessibleRole.Presentation;
        if (entry.Machine.IsPhone) picture.MarginTop = 12;
        Top.Child = icon;
        Top.AddOverlay(picture);
        CardBox.AddCssClass("activatable");

        start = Ui.IconButton("media-playback-start-symbolic", "Start", flat: true);
        start.OnClicked += (_, _) => window.Start(Name);
        stop = Ui.IconButton("media-playback-stop-symbolic", "Shut Down…", flat: true);
        stop.OnClicked += (_, _) => window.ShutDown(Name);
        more = Gtk.MenuButton.New();
        more.IconName = "view-more-symbolic";
        more.TooltipText = "More Actions";
        more.AddCssClass("flat");
        more.MenuModel = BuildMenu();
        Buttons.Append(start);
        Buttons.Append(stop);
        Buttons.Append(more);

        var group = Gio.SimpleActionGroup.New();
        void Add(string name, Action run)
        {
            var action = Gio.SimpleAction.New(name, null);
            action.OnActivate += (_, _) => run();
            group.AddAction(action);
            actions[name] = action;
        }
        Add("open", Activate);
        Add("start", () => window.Start(Name));
        Add("shut-down", () => window.ShutDown(Name));
        Add("turn-off", () => window.TurnOff(Name));
        Add("rename", () => window.Rename(Name));
        Add("settings", () => window.OpenSettings(Name));
        Add("delete", () => window.Delete(Name));
        Widget.InsertActionGroup("card", group);

        // The same menu under the pointer's second button, as everywhere on this desktop.
        var second = Gtk.GestureClick.New();
        second.Button = 3;
        second.OnPressed += (_, _) => more.Popup();
        CardBox.AddController(second);
        Update(entry);
    }

    public string Name => entry.Machine.Name;

    static Gio.Menu BuildMenu()
    {
        var menu = Gio.Menu.New();
        void Section(params (string Label, string Action, bool Hides)[] items)
        {
            var section = Gio.Menu.New();
            foreach (var (label, action, hides) in items)
            {
                var item = Gio.MenuItem.New(label, action);
                if (hides) item.SetAttributeValue("hidden-when", GLib.Variant.NewString("action-disabled"));
                section.AppendItem(item);
            }
            menu.AppendSection(null, section);
        }
        Section(("_Open", "card.open", false), ("_Start", "card.start", true), ("Shut _Down…", "card.shut-down", true), ("_Turn Off…", "card.turn-off", true));
        Section(("_Rename…", "card.rename", false), ("S_ettings", "card.settings", false));
        Section(("De_lete…", "card.delete", false));
        return menu;
    }

    public override void Activate() => window.Open(Name);

    public void Update(LibraryEntry now)
    {
        entry = now;
        var machine = now.Machine;
        var state = Words.State(now);
        Title.SetText(Words.Title(machine));
        Line.SetText(now.State == EntryState.RunningElsewhere ? state : $"{state} · {Words.Version(machine)}");
        Ui.Name(Widget, $"{Words.Title(machine)}, {state}, {Words.Version(machine)}");
        // Read aloud one by one, "Start" alone wouldn't say which.
        Ui.Name(start, $"Start {Words.Title(machine)}");
        Ui.Name(stop, $"Shut Down {Words.Title(machine)}…");
        Ui.Name(more, $"More Actions for {Words.Title(machine)}");
        var stopped = now.State == EntryState.Stopped;
        start.Visible = stopped && machine.Installed;
        stop.Visible = now.State is EntryState.Running or EntryState.RunningElsewhere;
        actions["start"].SetEnabled(start.Visible);
        actions["shut-down"].SetEnabled(stop.Visible);
        actions["turn-off"].SetEnabled(now.State is EntryState.Running or EntryState.Starting or EntryState.Stopping);
        actions["delete"].SetEnabled(stopped);
        if (now.State is EntryState.Stopped or EntryState.Starting) Replace(null);
        else if (now.State == EntryState.RunningElsewhere) ShowKept();
    }

    /// <summary>Another process runs it: it leaves a small picture in the machine's folder now and then.</summary>
    void ShowKept()
    {
        var file = Path.Combine(entry.Directory, "thumbnail.png");
        if (!File.Exists(file)) return;
        try { Replace(Gdk.Texture.NewFromFilename(file)); }
        catch (Exception e) when (e is GLib.GException or IOException) { }   // half written: the next look has it
    }

    public void TakePicture(IScreen? screen)
    {
        if (entry.State == EntryState.RunningElsewhere) { ShowKept(); return; }
        if (screen is null || taking || entry.State is not (EntryState.Running or EntryState.Stopping)) return;
        taking = true;
        int wantedWidth = 320 * picture.ScaleFactor, wantedHeight = 160 * picture.ScaleFactor;
        _ = Task.Run(() =>
        {
            Gdk.Texture? next = null;
            try
            {
                byte[] pixels = [];
                var (width, height) = screen.CopyFrame(ref pixels);
                if (width > 0 && height > 0)
                {
                    // A phone is taller than the card: its height decides.
                    (width, height) = Pixels.FitTo(pixels, width, height, screen.IsTouch ? 1 : wantedWidth, wantedHeight);
                    next = Pixels.Texture(pixels, width, height);
                }
            }
            catch (Exception e) when (e is Failure or IOException or ObjectDisposedException) { }
            Ui.Post(() => { taking = false; if (next is not null) Replace(next); });
        });
    }

    void Replace(Gdk.Texture? next)
    {
        picture.SetPaintable(next);
        shown?.Dispose();
        shown = next;
        icon.Visible = next is null;
    }

    public override void Close() => Replace(null);
}

/// <summary>A machine being made: what is happening, how far it is, and a way out. A failed one says why and can be tried again.</summary>
public sealed class SetupCard : Card
{
    readonly ISetupJob job;
    readonly AppServices services;
    readonly MainWindow window;
    readonly Gtk.ProgressBar bar = Gtk.ProgressBar.New();
    readonly Gtk.Label status = Ui.Label("", "caption"), amount = Ui.Label("", "caption", "dim-label", "numeric");
    readonly Gtk.Box work, failed;
    readonly Gtk.Label why = Ui.Label("", "caption");
    readonly string title;
    bool closed;

    public SetupCard(ISetupJob job, AppServices services, MainWindow window)
    {
        (this.job, this.services, this.window) = (job, services, window);
        title = services.RequestOf(job).DisplayName ?? Words.Usual(job.Os);
        Title.SetText(title);

        foreach (var label in new[] { status, why }) { label.Wrap = true; label.Justify = Gtk.Justification.Center; label.Lines = 3; label.Ellipsize = Pango.EllipsizeMode.End; label.MaxWidthChars = 24; }
        work = Gtk.Box.New(Gtk.Orientation.Vertical, 9);
        work.Append(status);
        work.Append(bar);
        work.Append(amount);
        Ui.Name(bar, $"Setting up “{title}”");

        failed = Gtk.Box.New(Gtk.Orientation.Vertical, 9);
        failed.Append(Ui.Icon("dialog-warning-symbolic", 32, "dim-label"));
        failed.Append(why);
        var buttons = Gtk.Box.New(Gtk.Orientation.Horizontal, 6);
        buttons.Halign = Gtk.Align.Center;
        buttons.Homogeneous = true;
        buttons.Append(Ui.TextButton("_Remove", Remove));
        buttons.Append(Ui.TextButton("_Try Again", TryAgain));
        failed.Append(buttons);

        foreach (var part in new[] { work, failed }) { part.Valign = Gtk.Align.Center; part.MarginStart = part.MarginEnd = 18; }
        var both = Gtk.Box.New(Gtk.Orientation.Vertical, 0);
        both.Append(work);
        both.Append(failed);
        both.Valign = Gtk.Align.Center;
        Top.Child = both;

        var stop = Ui.IconButton("window-close-symbolic", "Stop Setting Up…", flat: true);
        stop.OnClicked += (_, _) => Stop();
        Buttons.Append(stop);
        Widget.Focusable = false;   // nothing to open yet; its buttons take the keyboard
        job.Changed += Changed;
        Update();
    }

    void Changed() => Ui.Post(() => { if (!closed) Update(); });

    void Update()
    {
        var state = job.State;
        work.Visible = state.Error is null;
        failed.Visible = !work.Visible;
        Buttons.Visible = work.Visible;
        why.SetText(state.Error ?? "");
        why.TooltipText = state.Error;
        status.SetText(state.Status);
        amount.SetText(state.Amount ?? "");
        amount.Visible = state.Amount is not null;
        if (state.Percent is { } percent) bar.Fraction = Math.Clamp(percent / 100, 0, 1); else bar.Pulse();
        var line = state.Error is not null ? "Setup stopped" : "Setting up" + (state.Percent is { } p ? $" · {p:0}%" : "");
        Line.SetText($"{line} · {Words.System(job.Os)}");
        Ui.Name(Widget, $"{title}, {line}, {Words.System(job.Os)}");
    }

    async void Stop()
    {
        var dialog = Ui.Question($"Stop Setting Up “{title}”?", Words.HasOwnWindow(job.Os) ? "You can set it up again later." : "An unfinished download is deleted. You can set it up again later.", "_Stop", Adw.ResponseAppearance.Destructive);
        dialog.SetResponseLabel("cancel", "_Keep Going");
        if (await Ui.AskAsync(window.Window, dialog) == "act") job.Cancel();
    }

    async void Remove()
    {
        try { await services.DismissSetup(job); }
        catch (Exception error) { window.Toast(Ui.Say(error)); }
    }

    void TryAgain()
    {
        if (services.Demo is not null) job.Cancel();   // the real library puts the new try in the failed one's place
        try { services.Library.Create(services.RequestOf(job)); }
        catch (Exception error) { window.Toast(Ui.Say(error)); }
    }

    /// <summary>Trying again makes a new job with the same name, and that needs a new card.</summary>
    public bool Shows(ISetupJob other) => ReferenceEquals(job, other);

    public override void Activate() { }
    public override void Close() { closed = true; job.Changed -= Changed; }
}
