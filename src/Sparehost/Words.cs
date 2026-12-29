using Sparehost.Engine;
using Sparehost.Engine.Apple;

namespace Sparehost.App;

/// <summary>Words and icons that more than one screen shows. The words are the Mac app's, with "computer" for "Mac".</summary>
public static class Words
{
    public static string Title(Machine machine) => machine.Title;

    /// <summary>What a machine is called until it gets a name of its own.</summary>
    public static string Usual(GuestOS os, string? device = null) => os switch
    {
        GuestOS.Ubuntu => "Ubuntu",
        GuestOS.Windows => "Windows 11",
        GuestOS.Android => device?.Contains("Tablet", StringComparison.OrdinalIgnoreCase) == true ? "Android tablet" : "Android phone",
        GuestOS.IOS => "iPhone",
        _ => "macOS",
    };

    /// <summary>What this machine is called without a name of its own.</summary>
    public static string Unnamed(Machine machine)
    {
        var plain = machine.Clone();
        plain.DisplayName = null;
        return Title(plain);
    }

    /// <summary>"Ubuntu 26.04 LTS", "Android 14", "Windows 11"; the system alone before its version is known.</summary>
    public static string Version(Machine machine) => machine.VersionTitle ?? System(machine.Guest);

    public static string System(GuestOS os) => os switch
    {
        GuestOS.MacOS => "macOS", GuestOS.Windows => "Windows 11", GuestOS.IOS => "iOS", GuestOS.Android => "Android", _ => "Ubuntu",
    };

    /// <summary>What the person picks in New Virtual Machine: an iPhone, not its iOS.</summary>
    public static string Kind(GuestOS os) => os == GuestOS.IOS ? "iPhone" : System(os);

    /// <summary>macOS and iPhone run in the window of someone else's tool: there is no screen here to show or press.</summary>
    public static bool HasOwnWindow(GuestOS os) => os is GuestOS.MacOS or GuestOS.IOS;

    /// <summary>The name of that tool.</summary>
    public static string Tool(GuestOS os) => os == GuestOS.MacOS ? MacOffer.Tool : IPhoneKind.ToolName(HostInfo.Current);

    /// <summary>The system as a sentence names it: "Windows", not "Windows 11".</summary>
    public static string Short(GuestOS os) => os == GuestOS.Windows ? "Windows" : System(os);

    public static string State(LibraryEntry entry) => entry.State switch
    {
        EntryState.Running => "Running",
        EntryState.Starting => "Starting…",
        EntryState.Stopping => "Shutting down…",
        EntryState.RunningElsewhere => "Running from the command line",
        EntryState.SettingUp => "Setting up",
        _ => entry.Machine.Installed ? "Off" : "Not set up yet",
    };

    /// <summary>Generic pictures, never a maker's logo: those are trademarks.</summary>
    public static string Icon(GuestOS os) => os switch
    {
        GuestOS.Ubuntu => "utilities-terminal-symbolic",
        GuestOS.Windows => "computer-symbolic",
        GuestOS.Android or GuestOS.IOS => "phone-symbolic",
        _ => "sparehost-laptop-symbolic",
    };

    public static string Gb(long bytes)
    {
        var value = Math.Max(bytes, 0) / 1e9;
        return value is > 0 and < 10 ? FormattableString.Invariant($"{value:0.#} GB") : $"{Math.Round(value)} GB";
    }

    /// <summary>The switches a kind of machine has on its toolbar, in order (port-map 8.1: a camera is for phones here).</summary>
    public static IReadOnlyList<string> Switches(GuestOS os) => os switch
    {
        GuestOS.Android => [Engine.Switches.Clipboard, Engine.Switches.Sound, Engine.Switches.Microphone, Engine.Switches.Camera],
        GuestOS.Ubuntu or GuestOS.Windows => [Engine.Switches.Clipboard, Engine.Switches.Sound, Engine.Switches.Microphone],
        GuestOS.MacOS => [Engine.Switches.Sound, Engine.Switches.Microphone, Engine.Switches.Camera],
        _ => [Engine.Switches.Clipboard],
    };

    /// <summary>The ones changed inside the system, so only while it runs.</summary>
    public static IReadOnlyList<string> InsideSwitches(GuestOS os) =>
        os is GuestOS.Ubuntu or GuestOS.Windows ? [Engine.Switches.Passwordless, Engine.Switches.Awake] : [];

    public static (string Title, string Icon) Switch(string name) => name switch
    {
        Engine.Switches.Clipboard => ("Sync Clipboard", "edit-paste-symbolic"),
        Engine.Switches.Sound => ("Sound", "audio-speakers-symbolic"),
        Engine.Switches.Microphone => ("Microphone", "audio-input-microphone-symbolic"),
        Engine.Switches.Camera => ("Camera", "camera-web-symbolic"),
        Engine.Switches.Passwordless => ("Make It Passwordless", "dialog-password-symbolic"),
        _ => ("Keep It Awake", "display-brightness-symbolic"),
    };

    /// <summary>What a switch says under its title in Preferences.</summary>
    public static string Explain(string name, GuestOS os) => (name, os) switch
    {
        (Engine.Switches.Clipboard, GuestOS.Android or GuestOS.IOS) => "Copy text on this computer or the phone, paste it on the other. Pictures and files don't cross.",
        (Engine.Switches.Clipboard, GuestOS.Windows) => "Copy on this computer or in Windows, paste in the other",
        (Engine.Switches.Clipboard, _) => "Copy on this computer or in Ubuntu, paste in the other. Text and pictures.",
        (Engine.Switches.Sound, _) => "Plays through this computer's speakers",
        (Engine.Switches.Microphone, GuestOS.Android) => "Apps on the phone hear this computer's microphone",
        (Engine.Switches.Microphone, GuestOS.Windows) => "Apps in Windows hear this computer's microphone",
        (Engine.Switches.Microphone, GuestOS.MacOS) => "Apps in macOS hear this computer's microphone",
        (Engine.Switches.Microphone, _) => "Hears this computer's microphone, for meetings and dictation",
        (Engine.Switches.Camera, GuestOS.MacOS) => "Apps in macOS see this computer's camera",
        (Engine.Switches.Camera, _) => "Apps on the phone see this computer's camera",
        (Engine.Switches.Passwordless, GuestOS.Windows) => "Removes its password: it signs in by itself when it starts",
        (Engine.Switches.Passwordless, _) => "Removes its password: it logs in by itself, and admin commands don't ask",
        (Engine.Switches.Awake, GuestOS.Windows) => "Its display stays on, and it never sleeps",
        _ => "Its screen stays on, and it never locks or sleeps",
    };
}
