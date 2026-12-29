using Sparehost.Engine;
using Sparehost.Engine.Apple;

namespace Sparehost.App;

/// <summary>One machine's page in Preferences: its name, its switches and its sizes.</summary>
sealed class MachineSettings
{
    readonly AppServices services;
    readonly MainWindow window;
    readonly Adw.PreferencesDialog dialog;
    readonly Machine machine;
    readonly List<(string Name, Adw.SwitchRow Row)> inside = [];
    Adw.PreferencesGroup? insideGroup;
    bool closed;

    public Adw.NavigationPage Page { get; }

    public MachineSettings(AppServices services, MainWindow window, Adw.PreferencesDialog dialog, Machine machine)
    {
        (this.services, this.window, this.dialog, this.machine) = (services, window, dialog, machine);
        var page = Adw.PreferencesPage.New();
        page.Add(About());
        if (Words.InsideSwitches(machine.Guest).Count > 0) page.Add(insideGroup = Inside());
        page.Add(Sharing());
        page.Add(SizeGroup());
        var frame = Adw.ToolbarView.New();
        frame.AddTopBar(Adw.HeaderBar.New());
        frame.Content = page;
        Page = Adw.NavigationPage.New(frame, Words.Title(machine));
        Page.OnHidden += (_, _) => { closed = true; };
        ReadInside();
    }

    IRunningMachine? Running => services.Library.Running(machine.Name);

    Adw.PreferencesGroup About()
    {
        var group = Adw.PreferencesGroup.New();
        var name = Adw.EntryRow.New();
        name.Title = "Name";
        name.SetText(Words.Title(machine));
        name.ShowApplyButton = true;
        name.OnApply += (_, _) =>
        {
            var text = name.GetText().Trim();
            window.SetName(machine.Name, text == Words.Unnamed(machine) ? "" : text);
            Page.Title = text.Length == 0 ? Words.Unnamed(machine) : text;
        };
        group.Add(name);
        if (machine.DeviceName is { } device) group.Add(Fact("Device", device));
        group.Add(Fact("System", Words.Version(machine)));
        return group;
    }

    /// <summary>A row that only tells something.</summary>
    static Adw.ActionRow Fact(string title, string text)
    {
        var row = Adw.ActionRow.New();
        row.Title = title;
        row.Subtitle = text;
        row.SubtitleSelectable = true;
        row.AddCssClass("property");
        return row;
    }

    // MARK: Switches

    Adw.PreferencesGroup Sharing()
    {
        var group = Adw.PreferencesGroup.New();
        group.Title = "Sharing";
        foreach (var name in Words.Switches(machine.Guest))
        {
            var words = Words.Explain(name, machine.Guest);
            // Sound and what it hears are wired up when a machine starts. A macOS machine takes its camera at once.
            if (Running is not null && name != Switches.Clipboard && !(name == Switches.Camera && machine.Guest == GuestOS.MacOS)) words += words.EndsWith('.') ? " Applies the next time it starts." : ". Applies the next time it starts.";
            group.Add(PreferencesDialog.Switch(Words.Switch(name).Title, words, services.Switches.IsOn(machine, name), on => Set(name, on)));
        }
        // What the tool that runs it always does: shown as it is, with the reason why it can't be moved.
        foreach (var feature in AppleFeatures.Of(machine.Guest, services.Host).Where(feature => feature.State == FeatureState.AlwaysOn))
        {
            var row = PreferencesDialog.Switch(feature.Name, feature.Words, true, _ => { });
            row.Sensitive = false;
            group.Add(row);
        }
        return group;
    }

    async void Set(string name, bool on) => await MachinePage.ApplySwitch(services, window, machine, name, on);

    /// <summary>The ones Sparehost changes inside the system, so only while it runs.</summary>
    Adw.PreferencesGroup Inside()
    {
        var group = Adw.PreferencesGroup.New();
        group.Title = $"Inside {Words.Short(machine.Guest)}";
        foreach (var name in Words.InsideSwitches(machine.Guest))
        {
            var row = PreferencesDialog.Switch(Words.Switch(name).Title, Words.Explain(name, machine.Guest), false, on => { if (!showing) ChangeInside(name, on); });
            inside.Add((name, row));
            group.Add(row);
        }
        return group;
    }

    GuestState? state;
    bool showing, asking;

    void ShowState()
    {
        showing = true;   // a switch moved by the app isn't a wish of the person's
        foreach (var (name, row) in inside) { row.Sensitive = state is not null && !asking; row.Active = state?.IsOn(name) == true; }
        showing = false;
        insideGroup!.Description = state is not null ? "" : GLib.Functions.MarkupEscapeText(
            services.Library.Entries.FirstOrDefault(e => e.Machine.Name == machine.Name)?.State is EntryState.Running or EntryState.RunningElsewhere or EntryState.Starting
                ? $"Waiting for “{Words.Title(machine)}” to finish starting…" : $"Start “{Words.Title(machine)}” to change these", -1);
    }

    /// <summary>Asks the machine how its own switches stand; again in a while when it isn't ready to say.</summary>
    async void ReadInside()
    {
        if (insideGroup is null || asking) return;
        asking = true;
        ShowState();
        try { state = await services.Inside.StateAsync(machine); }
        catch (Exception e) when (e is Failure or IOException or OperationCanceledException) { state = null; }
        asking = false;
        if (closed) return;
        ShowState();
        if (state is null) GLib.Functions.TimeoutAddSeconds(0, 3, () => { if (!closed) ReadInside(); return false; });
    }

    async void ChangeInside(string name, bool on)
    {
        if (state is not { } before) return;
        asking = true;
        ShowState();
        try
        {
            var needs = services.Inside.Needs(machine, name, on, before);
            if (needs is (false, false)) state = await services.Inside.ChangeAsync(machine, name, on, "", "");
            else if (await Passwords(needs.Current, needs.New) is var (now, next)) state = await services.Inside.ChangeAsync(machine, name, on, now, next);
        }
        catch (Exception error) { dialog.AddToast(Adw.Toast.New(GLib.Functions.MarkupEscapeText(Ui.Say(error), -1))); }
        asking = false;
        if (!closed) ShowState();
    }

    /// <summary>The passwords a change needs. They go straight to the machine and are kept nowhere here.</summary>
    async Task<(string Now, string Next)?> Passwords(bool needsNow, bool needsNext)
    {
        var system = Words.Short(machine.Guest);
        var list = Gtk.ListBox.New();
        list.AddCssClass("boxed-list");
        list.SelectionMode = Gtk.SelectionMode.None;
        Adw.PasswordEntryRow Row(string title, bool shown)
        {
            var row = Adw.PasswordEntryRow.New();
            row.Title = title;
            row.ActivatesDefault = true;
            if (shown) list.Append(row);
            return row;
        }
        Adw.PasswordEntryRow now = Row("Password it has now", needsNow), next = Row("New password", needsNext), again = Row("New password again", needsNext);
        var question = needsNext
            ? Ui.Question($"A New Password for “{Words.Title(machine)}”", $"Turning passwordless off gives {system} this password, and it asks for it when it starts. Sparehost doesn't keep it.", "_Set Password", Adw.ResponseAppearance.Suggested)
            : Ui.Question($"The Password of “{Words.Title(machine)}”", $"{system} needs it once, to remove it. Sparehost doesn't keep it.", "_Remove Password", Adw.ResponseAppearance.Suggested);
        question.ExtraChild = list;
        question.SetFocus(needsNow ? now : next);
        void Check() => question.SetResponseEnabled("act", (!needsNow || now.GetText().Length > 0) && (!needsNext || (next.GetText().Length > 0 && next.GetText() == again.GetText())));
        foreach (var row in new[] { now, next, again }) row.OnChanged += (_, _) => Check();
        Check();
        return await Ui.AskAsync(dialog, question) == "act" ? (now.GetText(), next.GetText()) : null;
    }

    // MARK: Sizes

    Adw.PreferencesGroup SizeGroup()
    {
        var plan = services.Sizes.ForExisting(machine);
        var group = Adw.PreferencesGroup.New();
        group.Title = "Sizes";
        group.Description = "Changes apply the next time it starts";
        group.Add(Sizes.Row("Cores", "", plan.Cores, machine.Cpu, 1, v => Later("cores", () => services.Sizes.Save(machine.Name, cores: v))));
        Adw.SpinRow? memory = null;
        memory = Sizes.Row("Memory", " GB", plan.MemoryGiB, machine.MemoryGiB, 1, v => { Caution(memory!, plan, v); Later("memory", () => services.Sizes.Save(machine.Name, memoryGiB: v)); });
        Caution(memory, plan, machine.MemoryGiB);
        group.Add(memory);
        if (machine.Guest == GuestOS.IOS)
        {
            group.Add(Fact("Storage", AppleFeatures.Of(machine.Guest, services.Host).First(feature => feature.Name == "Storage").Words));
            return group;
        }
        var storage = Sizes.Row("Storage", " GB", plan.StorageGiB, machine.DiskGiB, machine.IsAndroid ? 2 : 16, v => Later("storage", () => services.Sizes.Save(machine.Name, storageGiB: v)));
        storage.Subtitle = machine.IsAndroid
            ? "The most it can fill. It can be raised once, not lowered: Android can't give storage back."
            : "The most it can fill. It can be raised, not lowered." + (machine.Guest == GuestOS.MacOS ? " macOS then needs three commands typed inside it." : "");
        group.Add(storage);
        return group;
    }

    void Caution(Adw.SpinRow row, SizePlan plan, int memory) =>
        row.Subtitle = Sizes.Range(" GB", plan.MemoryGiB) + (services.Sizes.MemoryCaution(memory) is { } caution ? "\n" + caution : "");

    readonly Dictionary<string, int> turns = [];

    /// <summary>Holding + down passes through many numbers: only the one the person stops at is kept.</summary>
    void Later(string what, Action save)
    {
        var turn = turns[what] = turns.GetValueOrDefault(what) + 1;
        GLib.Functions.TimeoutAdd(0, 600, () =>
        {
            if (turns[what] != turn) return false;
            try { save(); } catch (Exception error) { dialog.AddToast(Adw.Toast.New(Ui.Say(error))); }
            return false;
        });
    }
}
