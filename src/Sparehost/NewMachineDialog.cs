using Sparehost.Engine;
using Sparehost.Engine.Apple;

namespace Sparehost.App;

/// <summary>New Virtual Machine: pick a system, then only what that system needs. Create hands it to the library and Home shows its progress.</summary>
public sealed partial class NewMachineDialog
{
    // The experimental ones come last. On a computer that can't have them they stay, and say why.
    static readonly GuestOS[] Systems = [GuestOS.Ubuntu, GuestOS.Windows, GuestOS.Android, GuestOS.MacOS, GuestOS.IOS];

    readonly AppServices services;
    readonly MainWindow window;
    readonly Adw.Dialog dialog = Adw.Dialog.New();
    readonly Adw.PreferencesPage page = Adw.PreferencesPage.New();
    readonly Gtk.Button create, cancel;
    readonly List<Adw.PreferencesGroup> groups = [];
    GuestOS system;
    string? unavailable;
    bool ready;

    // What was chosen. Kept while the person looks at another system.
    string name = "";
    bool nameEdited;
    readonly Dictionary<GuestOS, string?> versions = [];
    string? phone, discFile, discAddress;
    bool discIsFile = true, keepDownload;
    int? cores, memory, storage;

    public NewMachineDialog(AppServices services, MainWindow window, GuestOS? first)
    {
        (this.services, this.window) = (services, window);
        dialog.Title = "New Virtual Machine";
        dialog.ContentWidth = 640;
        dialog.ContentHeight = 700;

        cancel = Ui.TextButton("_Cancel", () => dialog.Close());
        create = Ui.TextButton("C_reate", Create, "suggested-action");
        var header = Adw.HeaderBar.New();
        header.ShowStartTitleButtons = header.ShowEndTitleButtons = false;
        header.PackStart(cancel);
        header.PackEnd(create);
        dialog.DefaultWidget = create;
        dialog.OnClosed += (_, _) => closed.Cancel();

        page.Add(Tiles(first ?? GuestOS.Ubuntu));
        var frame = Adw.ToolbarView.New();
        frame.AddTopBar(header);
        frame.Content = page;
        dialog.Child = frame;
        Choose(first ?? GuestOS.Ubuntu);
    }

    public void Present(Gtk.Widget parent) => dialog.Present(parent);

    // MARK: Systems

    Adw.PreferencesGroup Tiles(GuestOS first)
    {
        var tiles = Gtk.FlowBox.New();
        tiles.SelectionMode = Gtk.SelectionMode.None;
        tiles.Homogeneous = true;
        tiles.MinChildrenPerLine = 2;
        tiles.MaxChildrenPerLine = 5;
        tiles.ColumnSpacing = tiles.RowSpacing = 6;
        Ui.Name(tiles, "System");
        Gtk.ToggleButton? group = null;
        foreach (var os in Systems)
        {
            var here = services.Unavailable(os) is null;
            var words = Gtk.Box.New(Gtk.Orientation.Vertical, 3);
            var icon = Ui.Icon(Words.Icon(os), 32, "dim-label");
            icon.MarginBottom = 6;
            words.Append(icon);
            words.Append(Ui.Label(Words.Kind(os), "heading"));
            var apple = Words.HasOwnWindow(os);
            var line = here && apple ? Ui.Label("Experimental", "caption", "tag") : Ui.Label(here ? From(os) : apple ? "Needs Intel\nor AMD" : "Not on this\ncomputer", "caption", "dim-label");
            line.Justify = Gtk.Justification.Center;
            line.Halign = Gtk.Align.Center;
            words.Append(line);
            var tile = Gtk.ToggleButton.New();
            tile.Child = words;
            tile.WidthRequest = 96;
            tile.AddCssClass("card");
            tile.AddCssClass("kind-tile");
            if (!here) tile.AddCssClass("not-here");
            Ui.Name(tile, Words.Kind(os));
            Ui.Describe(tile, here ? apple ? "Experimental" : From(os).Replace('\n', ' ') : services.Unavailable(os)!);
            if (group is null) group = tile; else tile.SetGroup(group);
            tile.Active = os == first;
            tile.OnToggled += (_, _) => { if (tile.Active) Choose(os); };
            var child = Gtk.FlowBoxChild.New();
            child.Child = tile;
            child.AddCssClass("kind");
            child.Focusable = false;   // the tile itself takes the keyboard
            tiles.Append(child);
        }
        var box = Adw.PreferencesGroup.New();
        box.Add(tiles);
        return box;
    }

    static string From(GuestOS os) => os switch
    {
        GuestOS.Windows => "Your own\nlicence", GuestOS.Android => "From Google\nFree", _ => "From Canonical\nFree",
    };

    void Choose(GuestOS os)
    {
        system = os;
        unavailable = services.Unavailable(os);
        (cores, memory, storage) = (null, null, null);
        if (!nameEdited) name = Unused(Words.Usual(os, phone));
        Rebuild();
    }

    /// <summary>"Ubuntu", then "Ubuntu 2", "Ubuntu 3".</summary>
    string Unused(string wanted) => NameMaker.Unique(wanted, services.Library.Entries.Select(e => Words.Title(e.Machine))
        .Concat(services.Library.Setups.Select(s => services.RequestOf(s).DisplayName ?? Words.Usual(s.Os))).ToHashSet());

    /// <summary>The folder's name, from the name a person gave: "Work PC" gives "work-pc".</summary>
    string FolderName(string title) => NameMaker.Id(title, services.Library.Entries.Select(e => e.Machine.Name).Concat(services.Library.Setups.Select(s => s.Name)).ToHashSet());

    // MARK: The form

    void Rebuild()
    {
        foreach (var group in groups) page.Remove(group);
        groups.Clear();
        ready = false;
        var apple = unavailable is null && Words.HasOwnWindow(system);
        // The notice has its own two buttons, and nothing to create yet.
        create.Visible = cancel.Visible = !apple || services.Apple.Agreed;
        if (unavailable is { } why) Explain(why);
        else if (apple && !services.Apple.Agreed) Notice();
        else if (apple) AppleForm();
        else if (system == GuestOS.Android && !services.AndroidTerms.Agreed) Terms();
        else Form();
        UpdateCreate();
    }

    Adw.PreferencesGroup Group(string? title = null, string? description = null)
    {
        var group = Adw.PreferencesGroup.New();
        if (title is not null) group.Title = title;
        if (description is not null) group.Description = description;
        page.Add(group);
        groups.Add(group);
        return group;
    }

    void Explain(string why)
    {
        var status = Adw.StatusPage.New();
        status.AddCssClass("compact");
        status.IconName = Words.Icon(system);
        status.Title = $"{Words.Kind(system)} Can't Be Made Here";
        status.Description = why;
        Group().Add(status);
    }

    static Adw.ActionRow Info(string title, string text)
    {
        var row = Adw.ActionRow.New();
        row.Title = title;
        row.Subtitle = text;
        return row;
    }

    static Adw.ComboRow Combo(string title, IEnumerable<string> items, int selected, Action<int> chosen)
    {
        var row = Adw.ComboRow.New();
        row.Title = title;
        row.Model = Gtk.StringList.New([.. items]);
        row.Selected = (uint)Math.Max(0, selected);
        row.OnNotify += (_, args) => { if (args.Pspec.GetName() == "selected") chosen((int)row.Selected); };
        return row;
    }

    void Form()
    {
        ready = true;
        var first = Group();
        var nameRow = Adw.EntryRow.New();
        nameRow.Title = "Name";
        nameRow.SetText(name);
        nameRow.ActivatesDefault = true;
        nameRow.OnChanged += (_, _) => { if (nameRow.GetText() == name) return; name = nameRow.GetText(); nameEdited = name.Length > 0; UpdateCreate(); };
        first.Add(nameRow);

        if (system == GuestOS.Android)
        {
            phone ??= services.Catalog.Phones[0];
            var phones = services.Catalog.Phones;
            first.Add(Combo("Device", phones, phones.ToList().IndexOf(phone), i =>
            {
                phone = phones[i];
                if (nameEdited) return;
                name = Unused(Words.Usual(system, phone));
                nameRow.SetText(name);
            }));
        }
        var choices = services.Catalog.Versions(system);
        if (choices.Count > 0)
        {
            var chosen = versions[system] = versions.GetValueOrDefault(system) ?? choices.First(c => c.Recommended).Version;
            // Not in the choice itself: beside its title a row has room for about twenty letters.
            string Advice(string? version) => choices.Any(c => c.Version == version && c.Recommended) ? "Recommended" : "";
            Adw.ComboRow? row = null;
            row = Combo("Version", choices.Select(c => c.Title), choices.ToList().FindIndex(c => c.Version == chosen), i =>
            {
                versions[system] = choices[i].Version;
                row!.Subtitle = Advice(choices[i].Version);
                UpdateSpace();
            });
            row.Subtitle = Advice(chosen);
            first.Add(row);
        }
        if (system == GuestOS.Windows) Disc(first);

        if (system != GuestOS.IOS) Group().Add(system switch
        {
            GuestOS.Android => Info("With Google Play", "Sign in with a Google Account on the phone to get apps. No lock screen, so it is always ready."),
            GuestOS.Windows => Info("Sets itself up", "Installs with no window. Local account, no password."),
            GuestOS.MacOS => Info("Apple's installer needs you", $"Sparehost makes the virtual machine. You then install macOS in it, in {Words.Tool(system)}'s own window. The steps are shown."),
            _ => Info("Sets itself up", "Installs with no window, from Canonical's own disk. Its own account, no password."),
        });

        var space = Group();
        Space(space);
        Options(system == GuestOS.IOS ? space : Group());   // an iPhone has nothing but warnings there, usually none
    }

    // MARK: Windows' disc

    static string DiscPage(HostInfo host) => host.IsArm64 ? "https://www.microsoft.com/software-download/windows11arm64" : "https://www.microsoft.com/software-download/windows11";

    void Disc(Adw.PreferencesGroup group)
    {
        var file = Adw.ActionRow.New();
        file.Title = "Disc file";
        file.Subtitle = discFile is null ? "No file chosen" : Path.GetFileName(discFile);
        file.SubtitleLines = 1;
        file.UseMarkup = false;
        var choose = Ui.TextButton("C_hoose…", () => ChooseDisc(file));
        choose.Valign = Gtk.Align.Center;
        file.AddSuffix(choose);
        file.ActivatableWidget = choose;

        var address = Adw.EntryRow.New();
        address.Title = "Address of the disc (.iso)";
        address.InputPurpose = Gtk.InputPurpose.Url;
        address.SetText(discAddress ?? "");
        address.OnChanged += (_, _) => { discAddress = address.GetText().Trim(); UpdateCreate(); };

        void ShowSource() { file.Visible = discIsFile; address.Visible = !discIsFile; }
        group.Add(Combo("Windows installer", ["From a File", "From an Address"], discIsFile ? 0 : 1, i => { discIsFile = i == 0; ShowSource(); UpdateSpace(); }));
        group.Add(file);
        group.Add(address);
        ShowSource();

        var link = Adw.ActionRow.New();
        link.Title = "Get Windows 11 from Microsoft";
        link.Subtitle = $"Choose the disc image (ISO) for {(services.Host.IsArm64 ? "Arm64" : "x64")} devices and your language";
        link.Activatable = true;
        link.AddSuffix(Ui.Icon("web-browser-symbolic"));
        link.OnActivated += async (_, _) =>
        {
            try { await Gtk.UriLauncher.New(DiscPage(services.Host)).LaunchAsync(window.Window); }
            catch (Exception error) { window.Toast(Ui.Say(error)); }
        };
        group.Add(link);
    }

    async void ChooseDisc(Adw.ActionRow row)
    {
        var filter = Gtk.FileFilter.New();
        filter.Name = "Disc images";
        filter.AddSuffix("iso");
        var filters = Gio.ListStore.New(Gtk.FileFilter.GetGType());
        filters.Append(filter);
        var picker = Gtk.FileDialog.New();
        picker.Title = $"Choose a Windows 11 Disc for {(services.Host.IsArm64 ? "Arm64" : "x64")}";
        picker.Filters = filters;
        try
        {
            if (await picker.OpenAsync(window.Window) is not { } chosen) return;
            discFile = chosen.GetPath();
            row.Subtitle = discFile is null ? "No file chosen" : Path.GetFileName(discFile);
            UpdateSpace();
        }
        catch (GLib.GException) { }   // closed without choosing
    }

    // MARK: Google's terms

    async void Terms()
    {
        var group = Group("Google's Terms for Android", "Google makes its emulator for developing and testing apps. You are asked this once.");
        var text = Gtk.TextView.New();
        text.Editable = text.CursorVisible = false;
        text.WrapMode = Gtk.WrapMode.Word;
        text.TopMargin = text.BottomMargin = text.LeftMargin = text.RightMargin = 12;
        text.Buffer!.SetText("Asking Google for its terms…", -1);
        Ui.Name(text, "Google's terms");
        var scroll = Gtk.ScrolledWindow.New();
        scroll.Child = text;
        scroll.HeightRequest = 220;
        scroll.AddCssClass("card");
        scroll.Overflow = Gtk.Overflow.Hidden;
        group.Add(scroll);

        var link = Gtk.LinkButton.NewWithLabel(services.AndroidTerms.Address, "Read Them on Google's Website");
        var agree = Ui.TextButton("I _Agree", () => { services.AndroidTerms.Agree(); Rebuild(); }, "pill");
        agree.Sensitive = false;   // not before the text is there to read
        var buttons = Gtk.Box.New(Gtk.Orientation.Vertical, 6);
        buttons.MarginTop = 18;
        buttons.Halign = Gtk.Align.Center;
        buttons.Append(agree);
        buttons.Append(link);
        group.Add(buttons);
        try
        {
            var words = await services.AndroidTerms.TextAsync();
            // Agreed to before: Google's list had to be read first to know that.
            if (services.AndroidTerms.Agreed) { if (system == GuestOS.Android) Rebuild(); return; }
            text.Buffer.SetText(words, -1);
            agree.Sensitive = true;
        }
        catch (Exception error) { text.Buffer.SetText(Ui.Say(error), -1); }
    }

    // MARK: Space and options

    Adw.ActionRow? download, diskNote, memoryNote;
    Gtk.Label? need;
    Gtk.LevelBar? level;
    Adw.PreferencesRow? spaceRow;

    SizePlan Plan => services.Sizes.ForNew(system, versions.GetValueOrDefault(system), system == GuestOS.Windows && discIsFile);

    void Space(Adw.PreferencesGroup group)
    {
        (download, need, level, spaceRow) = (null, null, null, null);
        // An iPhone that exists is linked: nothing is downloaded and it takes no room.
        if (system != GuestOS.IOS) Room(group);
        diskNote = Info("", "");
        diskNote.AddPrefix(Ui.Icon("dialog-error-symbolic", 16, "error"));
        memoryNote = Info("", "");
        memoryNote.AddPrefix(Ui.Icon("dialog-warning-symbolic", 16, "warning"));
        group.Add(diskNote);
        group.Add(memoryNote);
        UpdateSpace();
    }

    void Room(Adw.PreferencesGroup group)
    {
        download = Info("Download", "");
        group.Add(download);
        need = Ui.Label("", "dim-label", "numeric");
        need.Hexpand = true;
        need.Xalign = 1;
        need.Ellipsize = Pango.EllipsizeMode.End;
        level = Gtk.LevelBar.New();
        // Its own colours mean "low battery": a full bar here isn't a good thing.
        foreach (var offset in new[] { "low", "high", "full" }) level.RemoveOffsetValue(offset);
        level.AddCssClass("space");
        Ui.Name(level, "Space it takes of what's free");
        var line = Gtk.Box.New(Gtk.Orientation.Horizontal, 12);
        line.Append(Ui.Label("Disk space"));
        line.Append(need);
        var box = Gtk.Box.New(Gtk.Orientation.Vertical, 9);
        box.MarginTop = box.MarginBottom = 14;
        box.MarginStart = box.MarginEnd = 12;
        box.Append(line);
        box.Append(level);
        var row = Adw.PreferencesRow.New();
        row.Child = box;
        row.Activatable = false;
        row.Focusable = false;
        group.Add(row);
        spaceRow = row;
    }

    void UpdateSpace()
    {
        if (diskNote is null) return;
        var plan = Plan;
        if (download is not null && need is not null && level is not null)
        {
            var from = system switch { GuestOS.Windows => "Microsoft", GuestOS.Android => "Google", _ => "Canonical" };
            download.Subtitle = system == GuestOS.MacOS ? "About 1 GB from Apple now, the rest while you install macOS"
                : plan.DownloadBytes == 0 ? "Nothing to download" : $"About {Words.Gb(plan.DownloadBytes)} from {from}";
            need.SetText($"Needs {Math.Ceiling(plan.NeededBytes / 1e9):0} GB · {Math.Floor(plan.FreeBytes / 1e9):0} GB available");
            Ui.Name(spaceRow!, $"Disk space: {need.GetText()}");
            level.Value = plan.FreeBytes > 0 ? Math.Min(1, (double)plan.NeededBytes / plan.FreeBytes) : 1;
            if (plan.Blocked) level.AddCssClass("short"); else level.RemoveCssClass("short");
        }
        diskNote.Title = plan.DiskWarning ?? "";
        diskNote.Visible = plan.DiskWarning is not null;
        memoryNote!.Title = plan.MemoryWarning ?? "";
        memoryNote.Visible = plan.MemoryWarning is not null;
        UpdateCreate();
    }

    void Options(Adw.PreferencesGroup group)
    {
        var plan = Plan;
        var expander = Adw.ExpanderRow.New();
        expander.Title = "Options";
        void Summary() => expander.Subtitle = $"{cores ?? plan.Cores.Recommended} cores, {memory ?? plan.MemoryGiB.Recommended} GB memory{(system == GuestOS.IOS ? "" : $", {storage ?? plan.StorageGiB.Recommended} GB storage")}";
        Summary();
        expander.AddRow(Sizes.Row("Cores", "", plan.Cores, cores ?? plan.Cores.Recommended, 1, v => { cores = v; Summary(); }));
        expander.AddRow(Sizes.Row("Memory", " GB", plan.MemoryGiB, memory ?? plan.MemoryGiB.Recommended, 1, v =>
        {
            memory = v;
            Summary();
            if (services.Sizes.MemoryCaution(v) is { } caution) { memoryNote!.Title = caution; memoryNote.Visible = true; } else UpdateSpace();
        }));
        var disk = Sizes.Row("Storage", " GB", plan.StorageGiB, storage ?? plan.StorageGiB.Recommended, system == GuestOS.Android ? 2 : 16, v => { storage = v; Summary(); });
        disk.Subtitle += "\n" + (system == GuestOS.Android ? "Takes only what the phone uses. It can be raised once later, not lowered." : "Takes only what it uses. It can be raised later, not lowered.")
            + (system == GuestOS.MacOS ? " macOS then needs three commands typed inside it." : "");
        if (system != GuestOS.IOS) expander.AddRow(disk);   // chosen in the tool when the phone was made
        if (system == GuestOS.Ubuntu || (system == GuestOS.Windows && !discIsFile))
        {
            var keep = Adw.SwitchRow.New();
            keep.Title = "Keep the Installer";
            keep.Subtitle = "Skips the download next time";
            keep.Active = keepDownload;
            keep.OnNotify += (_, args) => { if (args.Pspec.GetName() == "active") keepDownload = keep.Active; };
            expander.AddRow(keep);
        }
        group.Add(expander);
    }

    // MARK: Create

    void UpdateCreate()
    {
        var disc = system != GuestOS.Windows || (discIsFile ? discFile is not null
            : Uri.TryCreate(discAddress, UriKind.Absolute, out var address) && address.Scheme == Uri.UriSchemeHttps);
        create.Sensitive = ready && name.Trim().Length > 0 && disc && !Plan.Blocked && (!Words.HasOwnWindow(system) || AppleReady);
    }

    void Create()
    {
        var title = name.Trim();
        var windows = system == GuestOS.Windows;
        var request = new CreateRequest(FolderName(title), system)
        {
            DisplayName = title, Version = versions.GetValueOrDefault(system), Device = system == GuestOS.Android ? phone : null,
            Cpus = cores, MemoryGiB = memory, DiskGiB = storage, KeepInstaller = keepDownload,
            IsoPath = windows && discIsFile ? discFile : null, IsoUrl = windows && !discIsFile ? discAddress : null,
        };
        if (system == GuestOS.IOS) request = request.Linking(linked!.Folder);
        try
        {
            services.Library.Create(request);
            dialog.Close();
            window.GoHome();
        }
        catch (Exception error) { window.Toast(Ui.Say(error)); }
    }
}

/// <summary>A row for a size: its range and what Sparehost would choose are written under its name.</summary>
static class Sizes
{
    public static Adw.SpinRow Row(string title, string unit, SizeRange range, int now, int step, Action<int> changed)
    {
        var row = Adw.SpinRow.NewWithRange(range.Least, Math.Max(range.Most, range.Least), step);
        row.Title = title;
        row.Subtitle = Range(unit, range);
        row.Value = now;
        row.SubtitleLines = 0;
        row.OnNotify += (_, args) => { if (args.Pspec.GetName() == "value") changed((int)row.Value); };
        return row;
    }

    public static string Range(string unit, SizeRange range) =>
        range.Least >= range.Most ? $"{range.Most}{unit} is the most this computer can give"
        : $"{range.Least} to {range.Most}{unit}, {range.Recommended}{unit} recommended";
}
