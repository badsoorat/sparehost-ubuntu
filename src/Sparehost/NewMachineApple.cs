using Sparehost.Engine;
using Sparehost.Engine.Apple;

namespace Sparehost.App;

// New Virtual Machine for macOS and iPhone: Apple's notice once, then the tool that makes and runs them, then the form.
public sealed partial class NewMachineDialog
{
    /// <summary>What was found, kept until the person asks to look again.</summary>
    readonly Dictionary<GuestOS, AppleLook> looks = [];
    readonly HashSet<GuestOS> looking = [];
    readonly CancellationTokenSource closed = new();
    /// <summary>The phone to link.</summary>
    PhoneEntry? linked;

    bool AppleReady => looks.TryGetValue(system, out var look) && look.Problem is null && (system == GuestOS.MacOS || linked is not null);

    // MARK: Apple's notice

    void Notice()
    {
        var group = Group(AppleNotice.Heading, "You are asked this once.");
        var text = Ui.Label(AppleNotice.Text(Words.Tool(system)));
        text.Wrap = true;
        text.Xalign = 0;
        text.MarginTop = text.MarginBottom = text.MarginStart = text.MarginEnd = 12;
        var card = Gtk.Box.New(Gtk.Orientation.Vertical, 0);
        card.AddCssClass("card");
        card.Append(text);
        group.Add(card);

        var buttons = Gtk.Box.New(Gtk.Orientation.Horizontal, 12);
        buttons.MarginTop = 18;
        buttons.Halign = Gtk.Align.Center;
        buttons.Append(Ui.TextButton("_Cancel", () => dialog.Close(), "pill"));
        buttons.Append(Ui.TextButton("I _understand, continue", () => { services.Apple.Agree(); Rebuild(); }, "pill"));
        group.Add(buttons);
    }

    // MARK: The tool

    void AppleForm()
    {
        if (!looks.TryGetValue(system, out var look)) { Looking(); return; }
        Tool(look);
        if (!look.Found) return;   // nothing to choose yet
        if (system == GuestOS.IOS && !Phones(look)) return;
        Form();
    }

    void Looking()
    {
        var row = Info($"Looking for {Words.Tool(system)}…", "It also checks this computer, which can take some seconds");
        var spinner = Gtk.Spinner.New();
        spinner.Spinning = true;
        row.AddPrefix(spinner);
        Group(null, AppleWords.Experimental).Add(row);
        Look(system);
    }

    async void Look(GuestOS os)
    {
        if (!looking.Add(os)) return;
        AppleLook found;
        try { found = await services.Apple.LookAsync(os, closed.Token); }
        catch (OperationCanceledException) { return; }
        catch (Exception error) { found = new(Words.Tool(os), "", false, null, $"Sparehost couldn't look for {Words.Tool(os)}: {Ui.Say(error)}", [], []); }
        looking.Remove(os);
        looks[os] = found;
        if (!closed.IsCancellationRequested && system == os) Rebuild();
    }

    void Tool(AppleLook look)
    {
        var group = Group(look.Found || look.Page.Length == 0 ? $"Runs with {look.Tool}" : $"Needs {look.Tool}", AppleWords.Experimental);
        var again = Ui.TextButton("Check A_gain", () => { looks.Remove(system); Rebuild(); }, "flat");
        again.Valign = Gtk.Align.Center;
        group.HeaderSuffix = again;
        if (!look.Found)
        {
            // The address has a row of its own, to copy or open.
            group.Add(Line(look.Problem!.Replace($" Its page: {look.Page}", ""), "dialog-warning-symbolic", "warning"));
            if (look.Page.Length == 0) return;   // the looking itself failed
            var page = Info("Its page", look.Page);
            page.SubtitleSelectable = true;
            page.AddCssClass("property");
            page.AddSuffix(Ui.CopyButton(look.Page));
            var open = Ui.IconButton("web-browser-symbolic", "Open in the Browser", flat: true);
            open.Valign = Gtk.Align.Center;
            open.OnClicked += async (_, _) =>
            {
                try { await Gtk.UriLauncher.New(look.Page).LaunchAsync(window.Window); }
                catch (Exception error) { window.Toast(Ui.Say(error)); }
            };
            page.AddSuffix(open);
            group.Add(page);
            return;
        }
        var found = Line($"{look.Tool} is on this computer", "object-select-symbolic", "success");
        found.Subtitle = look.Version is { } version ? $"Version {version}" : "Version unknown";
        group.Add(found);
        if (look.Problem is { } problem) group.Add(Line(problem, "dialog-error-symbolic", "error"));
        foreach (var warning in look.Warnings) group.Add(Line(warning, "dialog-warning-symbolic", "warning"));
    }

    /// <summary>A sentence, whole, with its sign in front.</summary>
    static Adw.ActionRow Line(string text, string icon, string style)
    {
        var row = Adw.ActionRow.New();
        row.UseMarkup = false;
        row.Title = text;
        row.TitleLines = 0;
        row.AddPrefix(Ui.Icon(icon, 16, style));
        return row;
    }

    // MARK: The tool's phones

    /// <summary>The phones to pick from; how to make one when none is free. False when there is none to link.</summary>
    bool Phones(AppleLook look)
    {
        var free = look.Phones.Where(phone => phone.UsedBy is null).ToList();
        linked = free.FirstOrDefault(phone => phone.Folder == linked?.Folder) ?? free.FirstOrDefault();
        if (look.Phones.Count > 0)
        {
            var group = Group("Phone", $"The phones made with {look.Tool}. A virtual machine starts one of them.");
            Gtk.CheckButton? first = null;
            foreach (var phone in look.Phones)
            {
                var row = Adw.ActionRow.New();
                row.UseMarkup = false;
                row.Title = phone.Name;
                row.Subtitle = phone.UsedBy is { } name ? $"{phone.ModelName} · used by “{(window.Entry(name) is { } entry ? Words.Title(entry.Machine) : name)}”" : phone.ModelName;
                var pick = Gtk.CheckButton.New();
                pick.Valign = Gtk.Align.Center;
                if (first is null) first = pick; else pick.SetGroup(first);
                pick.Active = phone.Folder == linked?.Folder;
                pick.OnToggled += (_, _) => { if (pick.Active) linked = phone; };
                row.AddPrefix(pick);
                row.ActivatableWidget = pick;
                row.Sensitive = phone.UsedBy is null;
                group.Add(row);
            }
        }
        if (free.Count > 0) return true;

        var make = Group(look.Phones.Count == 0 ? "Make a Phone First" : "Make Another Phone",
            $"Sparehost can't make one, because {look.Tool}'s setup asks for an administrator's password in a terminal. Run these in {look.Tool}'s own folder, one after the other, then click Check Again.");
        foreach (var command in IPhoneKind.MakingCommands)
        {
            var row = Adw.ActionRow.New();
            row.UseMarkup = false;
            row.Title = command;
            row.TitleSelectable = true;
            row.AddCssClass("monospace");
            row.AddSuffix(Ui.CopyButton(command));
            make.Add(row);
        }
        return false;
    }
}
