using Sparehost.Engine;

namespace Sparehost.App;

/// <summary>Preferences: Sparehost's own, and a page for each machine. Every change applies at once, as GNOME's do.</summary>
public sealed class PreferencesDialog
{
    readonly AppServices services;
    readonly MainWindow window;
    readonly Adw.PreferencesDialog dialog = Adw.PreferencesDialog.New();
    readonly Adw.PreferencesPage machines = Adw.PreferencesPage.New();
    readonly Adw.PreferencesGroup list = Adw.PreferencesGroup.New();
    readonly List<(string Name, Adw.ActionRow Row)> rows = [];
    bool closed;

    /// <param name="machine">Opens this machine's page; "" opens the list of machines.</param>
    public PreferencesDialog(AppServices services, MainWindow window, string? machine = null)
    {
        (this.services, this.window) = (services, window);
        dialog.ContentWidth = 640;
        dialog.ContentHeight = 640;
        dialog.SearchEnabled = false;   // two short pages: nothing to look for
        dialog.Add(General());

        machines.Title = "Virtual Machines";
        machines.IconName = "computer-symbolic";
        machines.Add(list);
        dialog.Add(machines);
        FillList();
        services.Library.Changed += LibraryChanged;
        dialog.OnClosed += (_, _) => { closed = true; services.Library.Changed -= LibraryChanged; };
        if (machine is null) return;
        dialog.VisiblePage = machines;
        if (machine.Length > 0 && window.Entry(machine) is { } entry) Open(entry.Machine);
    }

    public void Present(Gtk.Widget parent) => dialog.Present(parent);

    void LibraryChanged() => Ui.Post(() => { if (!closed) FillList(); });

    // MARK: General

    internal static Adw.SwitchRow Switch(string title, string text, bool on, Action<bool> set)
    {
        var row = Adw.SwitchRow.New();
        row.Title = title;
        row.Subtitle = text;
        row.Active = on;
        row.OnNotify += (_, args) => { if (args.Pspec.GetName() == "active") set(row.Active); };
        return row;
    }

    Adw.PreferencesPage General()
    {
        var settings = services.Settings;
        var page = Adw.PreferencesPage.New();
        page.Title = "General";
        page.IconName = "preferences-system-symbolic";

        var behaviour = Adw.PreferencesGroup.New();
        behaviour.Add(Switch("Keep Toolbar in Full Screen", "The buttons stay visible when the window fills the screen", settings.KeepToolbarInFullScreen, on => settings.KeepToolbarInFullScreen = on));
        behaviour.Add(Switch("Ask Before Closing a Tab", "Closing a tab shuts its virtual machine down", settings.AskBeforeClosingTab, on => settings.AskBeforeClosingTab = on));
        page.Add(behaviour);

        var updates = Adw.PreferencesGroup.New();
        updates.Title = "Updates";
        var install = Switch("Install Updates Automatically", "Downloaded quietly, installed when Sparehost quits", settings.InstallUpdates, on => settings.InstallUpdates = on);
        install.Sensitive = settings.CheckForUpdates;
        updates.Add(Switch("Check for Updates Automatically", "Once a day, from Sparehost's releases on GitHub", settings.CheckForUpdates, on => { settings.CheckForUpdates = on; install.Sensitive = on; }));
        updates.Add(install);
        updates.Add(UpdateRow());
        page.Add(updates);
        return page;
    }

    Adw.ActionRow UpdateRow()
    {
        var updater = services.Updates;
        var row = Adw.ActionRow.New();
        row.Title = $"Sparehost {updater.Version}";
        var check = Ui.TextButton("Check _Now", async () =>
        {
            try { await updater.CheckAsync(); }
            catch (Exception error) { dialog.AddToast(Adw.Toast.New(Ui.Say(error))); }
        });
        check.Valign = Gtk.Align.Center;
        row.AddSuffix(check);
        void Show() { row.Subtitle = updater.Status; check.Sensitive = !updater.Checking; }
        void Changed() => Ui.Post(() => { if (!closed) Show(); });
        Show();
        updater.Changed += Changed;
        dialog.OnClosed += (_, _) => updater.Changed -= Changed;
        return row;
    }

    // MARK: Machines

    void FillList()
    {
        var entries = services.Library.Entries;
        if (!rows.Select(r => r.Name).SequenceEqual(entries.Select(e => e.Machine.Name)) || rows.Count == 0)
        {
            foreach (var (_, row) in rows) list.Remove(row);
            rows.Clear();
            foreach (var entry in entries)
            {
                var row = Adw.ActionRow.New();
                row.UseMarkup = false;
                row.AddPrefix(Ui.Icon(Words.Icon(entry.Machine.Guest)));
                row.AddSuffix(Ui.Icon("go-next-symbolic"));
                row.Activatable = true;
                var name = entry.Machine.Name;
                row.OnActivated += (_, _) => { if (window.Entry(name) is { } now) Open(now.Machine); };
                list.Add(row);
                rows.Add((name, row));
            }
            list.Description = entries.Count == 0 ? "There are no virtual machines yet" : "";
        }
        foreach (var (entry, (_, row)) in entries.Zip(rows))
        {
            row.Title = Words.Title(entry.Machine);
            row.Subtitle = $"{Words.State(entry)} · {Words.Version(entry.Machine)}";
        }
    }

    void Open(Machine machine) => dialog.PushSubpage(new MachineSettings(services, window, dialog, machine).Page);
}
