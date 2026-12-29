namespace Sparehost.App;

/// <summary>About Sparehost and Keyboard Shortcuts.</summary>
static class Dialogs
{
    public static void About(Gtk.Widget parent, AppServices services)
    {
        var about = Adw.AboutDialog.New();
        about.ApplicationIcon = SparehostApplication.Id;
        about.ApplicationName = "Sparehost";
        about.DeveloperName = "badsoorat";
        about.Version = services.Updates.Version;
        about.Comments = "Ubuntu, Windows and Android on this computer, each in its own virtual machine.";
        about.Website = SparehostApplication.Website;
        about.IssueUrl = SparehostApplication.Website + "/issues";
        about.Copyright = "© 2026 badsoorat (Sparehost)\n© 2026 Govijr (terminal-mac)";
        about.LicenseType = Gtk.License.MitX11;
        about.AddLegalSection("QEMU", "© Fabrice Bellard and the QEMU project's developers. Runs the Ubuntu and Windows machines. It comes from Ubuntu's own packages.", Gtk.License.Gpl20Only, null);
        about.AddLegalSection("GTK", "© The GTK Team", Gtk.License.Lgpl21, null);
        about.AddLegalSection("libadwaita", "© Purism SPC and the GNOME project's contributors", Gtk.License.Lgpl21, null);
        about.AddLegalSection("Gir.Core", "© Marcel Tiede and the Gir.Core contributors", Gtk.License.MitX11, null);
        about.AddLegalSection(".NET", "© .NET Foundation and Contributors", Gtk.License.MitX11, null);
        about.AddLegalSection("Android Emulator", "© Google LLC and the Android Open Source Project. Not part of Sparehost: this computer downloads it from Google after you agree to Google's terms.", Gtk.License.Unknown, null);
        about.AddLegalSection("Names", "Ubuntu is a trademark of Canonical Ltd., Windows of Microsoft, Android of Google LLC, and macOS and iOS of their owners. Sparehost is not made or endorsed by any of them.", Gtk.License.Unknown, null);
        about.Present(parent);
    }

    /// <summary>Gtk.ShortcutsWindow, because Adw.ShortcutsDialog needs a newer libadwaita than Ubuntu 24.04 has.</summary>
    public static void Shortcuts(Gtk.Window parent)
    {
        var builder = Gtk.Builder.NewFromString(ShortcutsUi(), -1);
        var shortcuts = (Gtk.ShortcutsWindow)builder.GetObject("shortcuts")!;
        shortcuts.TransientFor = parent;
        shortcuts.Present();
    }

    static string ShortcutsUi()
    {
        static string Group(string title, params (string Keys, string Words)[] items) =>
            $"""<child><object class="GtkShortcutsGroup"><property name="title">{title}</property>""" +
            string.Concat(items.Select(i => $"""<child><object class="GtkShortcutsShortcut"><property name="accelerator">{i.Keys.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;")}</property><property name="title">{i.Words}</property></object></child>""")) +
            "</object></child>";
        return """<interface><object class="GtkShortcutsWindow" id="shortcuts"><property name="modal">1</property><child><object class="GtkShortcutsSection"><property name="section-name">all</property><property name="max-height">12</property>"""
            + Group("General", ("<Control>n", "New Virtual Machine"), ("<Control>comma", "Preferences"), ("<Control>question", "Keyboard Shortcuts"), ("F10", "Main Menu"), ("<Control>q", "Quit"))
            + Group("Tabs", ("<Control>Tab", "Next Tab"), ("<Control><Shift>Tab", "Previous Tab"), ("<Alt>1...9", "Go to a Tab"), ("<Control>w", "Close Tab"))
            + Group("Virtual Machine", ("F11", "Full Screen"), ("<Control><Shift>s", "Take Screenshot"), ("Control_L&Alt_L", "Take the Keyboard Back"))
            + "</object></child></object></interface>";
    }
}
