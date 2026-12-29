// The engine's shared contract: the types every part of Sparehost agrees on.
// The engine has no window toolkit in it, so the same code runs under the Ubuntu app (GTK) and the Windows app.
// The files on disk, the command line and the words follow the Mac app, so one agent skill drives all three.

using System.Text.Json;
using System.Text.Json.Serialization;

namespace Sparehost.Engine;

/// <summary>An error a person can read. The command line prints it as "sparehost: MESSAGE" and exits 1.</summary>
public sealed class Failure(string message) : Exception(message);

/// <summary>What a machine runs. On disk: "macos", "windows", "ios", "android", "ubuntu" (the Mac app's words).</summary>
[JsonConverter(typeof(GuestOSConverter))]
public enum GuestOS { MacOS, Windows, IOS, Android, Ubuntu }

public static class GuestOSWords
{
    public static string Word(this GuestOS os) => os switch
    {
        GuestOS.MacOS => "macos", GuestOS.Windows => "windows", GuestOS.IOS => "ios", GuestOS.Android => "android", _ => "ubuntu",
    };
    public static GuestOS? Parse(string? word) => word switch
    {
        "macos" => GuestOS.MacOS, "windows" => GuestOS.Windows, "ios" => GuestOS.IOS, "android" => GuestOS.Android, "ubuntu" => GuestOS.Ubuntu, _ => null,
    };
}

public sealed class GuestOSConverter : JsonConverter<GuestOS>
{
    public override GuestOS Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
        GuestOSWords.Parse(reader.GetString()) ?? throw new JsonException("unknown os");
    public override void Write(Utf8JsonWriter writer, GuestOS value, JsonSerializerOptions options) => writer.WriteStringValue(value.Word());
}

/// <summary>machine.json: one machine. The keys are the Mac app's; a key with no value is left out.</summary>
public sealed partial class Machine
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("cpu")] public int Cpu { get; set; }
    [JsonPropertyName("memoryGiB")] public int MemoryGiB { get; set; }
    [JsonPropertyName("diskGiB")] public int DiskGiB { get; set; }
    [JsonPropertyName("width")] public int Width { get; set; } = 1280;
    [JsonPropertyName("height")] public int Height { get; set; } = 800;
    [JsonPropertyName("network")] public bool Network { get; set; } = true;
    [JsonPropertyName("installed")] public bool Installed { get; set; }
    [JsonPropertyName("scale")] public int? Scale { get; set; }
    /// <summary>The name its tab shows, if it was renamed. The folder name (Name) stays its ID.</summary>
    [JsonPropertyName("displayName")] public string? DisplayName { get; set; }
    [JsonPropertyName("osVersion")] public string? OsVersion { get; set; }
    [JsonPropertyName("osBuild")] public string? OsBuild { get; set; }
    /// <summary>Read it through Guest. Left out means macOS (a Mac app's old file); this app always writes it.</summary>
    [JsonPropertyName("os")] public GuestOS? Os { get; set; }
    /// <summary>A phone's model as its maker names it ("pixel_8"), and that model's name ("Pixel 8").</summary>
    [JsonPropertyName("device")] public string? Device { get; set; }
    [JsonPropertyName("deviceName")] public string? DeviceName { get; set; }

    [JsonIgnore] public GuestOS Guest => Os ?? GuestOS.MacOS;
    [JsonIgnore] public bool IsWindows => Guest == GuestOS.Windows;
    [JsonIgnore] public bool IsUbuntu => Guest == GuestOS.Ubuntu;
    [JsonIgnore] public bool IsAndroid => Guest == GuestOS.Android;
    [JsonIgnore] public bool IsPhone => Guest is GuestOS.Android or GuestOS.IOS;

    public Machine Clone() => (Machine)MemberwiseClone();
}

public static class EngineJson
{
    /// <summary>How every file of ours is written: nulls left out, as the Mac app does.</summary>
    public static readonly JsonSerializerOptions Options = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };
}

/// <summary>
/// Where machines live. The root is SPAREHOST_HOME if set (tests use it), else the platform's data folder
/// (Linux: $XDG_DATA_HOME/sparehost, usually ~/.local/share/sparehost). Inside: machines/NAME/machine.json, cache/.
/// </summary>
public sealed partial class Store
{
    public string Root { get; }

    public Store(string? root = null)
    {
        Root = root ?? (Environment.GetEnvironmentVariable("SPAREHOST_HOME") is { Length: > 0 } home ? home : DefaultRoot);
    }

    public static string DefaultRoot
    {
        get
        {
            if (OperatingSystem.IsWindows())
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Sparehost");
            var data = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
            if (string.IsNullOrEmpty(data)) data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share");
            return Path.Combine(data, "sparehost");
        }
    }

    /// <summary>True when this is the person's real folder, not a test copy.</summary>
    public bool IsDefault => Path.GetFullPath(Root) == Path.GetFullPath(DefaultRoot);
    public string MachinesFolder => Path.Combine(Root, "machines");
    public string CacheFolder => Path.Combine(Root, "cache");

    /// <summary>A machine's folder. Throws Failure for a name that is not allowed.</summary>
    public string Directory(string name)
    {
        ValidateName(name);
        return Path.Combine(MachinesFolder, name);
    }

    public bool Exists(string name) => File.Exists(Path.Combine(MachinesFolder, name, "machine.json"));

    public Machine Load(string name)
    {
        var file = Path.Combine(Directory(name), "machine.json");
        if (!File.Exists(file))
            throw new Failure($"VM '{name}' does not exist. `sparehost ls` lists the ones there; `sparehost create` makes one (see sparehost --help).");
        return JsonSerializer.Deserialize<Machine>(File.ReadAllBytes(file), EngineJson.Options) ?? throw new Failure($"VM '{name}' has an unreadable machine.json.");
    }

    /// <summary>Writes machine.json in one step (a reader never sees half a file).</summary>
    public void Save(Machine machine)
    {
        var folder = Directory(machine.Name);
        System.IO.Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, "machine.json");
        var part = file + ".part-" + Environment.ProcessId;
        File.WriteAllBytes(part, JsonSerializer.SerializeToUtf8Bytes(machine, EngineJson.Options));
        // Only its owner reads a machine's file, like its folder.
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(part, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        File.Move(part, file, overwrite: true);
    }

    /// <summary>Every machine that can be read, sorted by folder name.</summary>
    public IReadOnlyList<Machine> All()
    {
        if (!System.IO.Directory.Exists(MachinesFolder)) return [];
        var found = new List<Machine>();
        foreach (var folder in System.IO.Directory.GetDirectories(MachinesFolder).OrderBy(f => Path.GetFileName(f), StringComparer.Ordinal))
        {
            try
            {
                var file = Path.Combine(folder, "machine.json");
                if (File.Exists(file) && JsonSerializer.Deserialize<Machine>(File.ReadAllBytes(file), EngineJson.Options) is { } machine) found.Add(machine);
            }
            catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { }
        }
        return found;
    }

    /// <summary>The Mac app's rule and its words.</summary>
    public static void ValidateName(string name)
    {
        static bool Plain(char c) => c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9';
        var ok = name.Length is >= 1 and <= 48 && Plain(name[0]) && name.All(c => Plain(c) || c is '_' or '-');
        if (!ok) throw new Failure("VM names must be 1–48 letters, numbers, underscores or hyphens, starting with a letter or number");
    }
}

// MARK: Running machines

public enum RunState { Stopped, Starting, Running, Stopping }

[Flags] public enum PointerButtons { None = 0, Left = 1, Middle = 2, Right = 4 }

/// <summary>
/// A machine's screen and its keyboard and pointer. The window toolkit draws from it and feeds it; the command line's
/// `action` (screenshot, type, key, click, scroll) uses the same calls. All members may be called from any thread.
/// </summary>
public interface IScreen
{
    int Width { get; }
    int Height { get; }
    /// <summary>A phone: a press is a finger on the glass and there is no pointer to show.</summary>
    bool IsTouch { get; }
    /// <summary>
    /// Copies the newest picture into <paramref name="into"/> (grown if too small): 4 bytes a pixel in the order blue,
    /// green, red, unused; rows top to bottom; no padding. Returns the picture's width and height.
    /// </summary>
    (int Width, int Height) CopyFrame(ref byte[] into);
    /// <summary>The picture changed inside this rectangle (x, y, width, height). A new size reports the whole picture.</summary>
    event Action<int, int, int, int>? Damaged;
    /// <summary>The pointer (or finger) is at x, y in the picture's pixels with these buttons held.</summary>
    void Pointer(int x, int y, PointerButtons buttons);
    /// <summary>Wheel notches at the pointer. Positive dy moves the page's content up (reading further down); positive dx reads further right.</summary>
    void Scroll(int dx, int dy);
    /// <summary>A key by its Linux evdev code (KEY_A = 30, KEY_LEFTMETA = 125, ...), pressed or released.</summary>
    void Key(int evdevCode, bool down);
    /// <summary>Types text as a person would, and returns when the last key is up. Throws Failure for text it can't type.</summary>
    Task TypeAsync(string text, CancellationToken cancel = default);
}

/// <summary>
/// One machine that is on (or about to be), owned by this process. Made by IMachineKind.Open; started once.
/// </summary>
public interface IRunningMachine : IAsyncDisposable
{
    Machine Machine { get; }
    string Directory { get; }
    RunState State { get; }
    /// <summary>The screen, once there is one; null before that and after the machine stopped.</summary>
    IScreen? Screen { get; }
    /// <summary>State or Screen changed. Raised on any thread.</summary>
    event Action? Changed;
    /// <summary>Starts it. Returns when it is running (its screen may still be booting); throws Failure if it can't start.</summary>
    Task StartAsync(CancellationToken cancel = default);
    /// <summary>Asks the system inside to shut down, as its own power button would. Returns at once.</summary>
    Task RequestStopAsync();
    /// <summary>
    /// Finishes with the reason when the shutdown that was asked for last (or a turning off) couldn't be done and the machine is
    /// still on; until then it is unfinished. Null: nothing was asked, or this kind of machine never finds out.
    /// </summary>
    Task<string>? StopRefused => null;
    /// <summary>Turns it off now, like pulling the plug.</summary>
    Task TurnOffAsync();
    /// <summary>Finishes when the machine has stopped, however that came about.</summary>
    Task Stopped { get; }
    /// <summary>
    /// A switch changed while it runs (Switches.Clipboard, .Sound, ...). Applies it now if this kind can; a kind that
    /// can only apply it at the next start returns false.
    /// </summary>
    Task<bool> ApplySwitchAsync(string name, bool on, CancellationToken cancel = default);
    /// <summary>
    /// Anything else the command line asks of this kind of machine through the mailbox (for example "passwordless").
    /// Returns the reply's values; throws Failure with the words for the person. Unknown action: Failure.
    /// </summary>
    Task<IReadOnlyDictionary<string, string>> AskAsync(string action, IReadOnlyDictionary<string, string> arguments, CancellationToken cancel = default);
}

// MARK: Kinds of machine

/// <summary>What `create` was asked for. Nulls mean "the kind's own default".</summary>
public sealed record CreateRequest(string Name, GuestOS Os)
{
    public string? DisplayName { get; init; }
    public int? Cpus { get; init; }
    public int? MemoryGiB { get; init; }
    public int? DiskGiB { get; init; }
    public int? Width { get; init; }
    public int? Height { get; init; }
    /// <summary>"26.04", "14", ...</summary>
    public string? Version { get; init; }
    /// <summary>A phone model's name, "Pixel 8".</summary>
    public string? Device { get; init; }
    /// <summary>Windows: the disc, as a file here or an address to download.</summary>
    public string? IsoPath { get; init; }
    public string? IsoUrl { get; init; }
    public bool KeepInstaller { get; init; }
    public bool Offline { get; init; }
}

/// <summary>What this computer is, as far as machines care.</summary>
public sealed record HostInfo(bool IsArm64, bool IsLinux, bool IsWindows, long MemoryBytes, int Cores)
{
    public static HostInfo Current => new(
        System.Runtime.InteropServices.RuntimeInformation.OSArchitecture == System.Runtime.InteropServices.Architecture.Arm64 && Environment.GetEnvironmentVariable("SPAREHOST_TEST_PRETEND_X64") != "1",
        OperatingSystem.IsLinux(), OperatingSystem.IsWindows(),
        GC.GetGCMemoryInfo().TotalAvailableMemoryBytes, Environment.ProcessorCount);
}

/// <summary>One kind of machine: how to make one and how to run one.</summary>
public interface IMachineKind
{
    GuestOS Os { get; }
    /// <summary>Null when this kind works on this computer; else one sentence saying why it can't (shown in the app and by `create`).</summary>
    string? Unavailable(HostInfo host);
    /// <summary>
    /// Makes the machine: downloads, installs, sets it up with no window, and writes machine.json with Installed = true.
    /// Reports through <paramref name="say"/> in the lines of Say (the app shows them as progress). Throws Failure.
    /// A cancelled or failed setup leaves no half-made machine behind unless it can be resumed by running it again.
    /// </summary>
    Task CreateAsync(CreateRequest request, HostServices host, Action<string> say, CancellationToken cancel);
    /// <summary>A stopped machine, ready to start. Does not touch the disk until StartAsync.</summary>
    IRunningMachine Open(Machine machine, HostServices host);
}

/// <summary>The lines a setup reports. The app and agents read them, so the shapes are fixed (they are the Mac app's).</summary>
public static class Say
{
    /// <summary>"Finding Ubuntu 26.04…"</summary>
    public static string Finding(string what) => $"Finding {what}…";
    /// <summary>"Downloading Ubuntu: 53% (0.5 / 0.9 GB)". <paramref name="system"/> is "Ubuntu", "Android" or "Windows". 1 GB = 1,000,000,000 bytes.</summary>
    public static string Downloading(string system, long done, long total)
    {
        var percent = total > 0 ? (int)Math.Clamp(done * 100 / total, 0, 100) : 0;
        return FormattableString.Invariant($"Downloading {system}: {percent}% ({done / 1e9:0.0} / {total / 1e9:0.0} GB)");
    }
    /// <summary>"Checking the Ubuntu disk…", "Checking the Windows disc…"</summary>
    public static string Checking(string what) => $"Checking the {what}…";
    /// <summary>"Installing Ubuntu: 41%"</summary>
    public static string Installing(string system, int percent) => $"Installing {system}: {Math.Clamp(percent, 0, 100)}%";
    /// <summary>"Installing Android…" for a step that can't be measured.</summary>
    public static string Installing(string system) => $"Installing {system}…";
    /// <summary>"Ubuntu is installed.", "Windows is installed."</summary>
    public static string Installed(string system) => $"{system} is installed.";
}

// MARK: What the host program gives the engine

/// <summary>The names of the per-machine switches, as `sparehost set NAME SWITCH on|off` spells them.</summary>
public static class Switches
{
    public const string Clipboard = "clipboard", Sound = "sound", Microphone = "microphone", Camera = "camera",
        Passwordless = "passwordless", Awake = "awake";
}

/// <summary>A machine's switches as saved. Each kind's defaults follow the Mac app's catalog.</summary>
public interface IMachineSwitches
{
    bool IsOn(Machine machine, string name);
    void Set(Machine machine, string name, bool on);
}

/// <summary>What was copied: text, or a picture as PNG bytes, or both. Files never cross.</summary>
public sealed record ClipboardContent(string? Text, byte[]? Png);

/// <summary>The clipboard of the computer Sparehost runs on. The app gives the real one; tests give a private one.</summary>
public interface IHostClipboard
{
    /// <summary>Something new was copied on this computer (not by Write). Raised on any thread.</summary>
    event Action? Copied;
    Task<ClipboardContent?> ReadAsync(CancellationToken cancel = default);
    Task WriteAsync(ClipboardContent content, CancellationToken cancel = default);
}

/// <summary>Everything a kind of machine may use from the program it runs in.</summary>
public sealed record HostServices(Store Store, IMachineSwitches Switches, IHostClipboard Clipboard)
{
    public HostInfo Info { get; init; } = HostInfo.Current;
}

/// <summary>runtime.log in a machine's folder: one line a message, "2026-12-29T08:30:00Z message".</summary>
public static class RuntimeLog
{
    static readonly object Gate = new();
    public static void Append(string machineDirectory, string message)
    {
        try
        {
            lock (Gate) File.AppendAllText(Path.Combine(machineDirectory, "runtime.log"), $"{DateTime.UtcNow:yyyy-MM-ddTHH:mm:ssZ} {message}\n");
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}

// MARK: The library the app shows

public enum EntryState { Stopped, SettingUp, Starting, Running, Stopping, RunningElsewhere }

/// <summary>One card on Home.</summary>
public sealed record LibraryEntry(Machine Machine, string Directory, EntryState State);

/// <summary>What a setup shows while it runs: one line, a bar, one line under the bar.</summary>
public sealed record SetupState(string Status, double? Percent, string? Amount, string? Error, bool Finished);

public interface ISetupJob
{
    string Name { get; }
    GuestOS Os { get; }
    SetupState State { get; }
    event Action? Changed;
    void Cancel();
}

/// <summary>
/// The machines of one Store and what each is doing. One per process. The app's Home and tabs are drawn from it; the
/// command line's `start` uses it too. Events come on any thread.
/// </summary>
public interface ILibrary : IDisposable
{
    IReadOnlyList<LibraryEntry> Entries { get; }
    IReadOnlyList<ISetupJob> Setups { get; }
    event Action? Changed;
    /// <summary>A machine this process runs, or null.</summary>
    IRunningMachine? Running(string name);
    Task<IRunningMachine> StartAsync(string name, CancellationToken cancel = default);
    /// <summary>Shuts it down politely, or at once with force. Returns when it has stopped.</summary>
    Task StopAsync(string name, bool force = false);
    /// <summary>Starts a setup (it runs `sparehost create` as its own process, as the Mac app does).</summary>
    ISetupJob Create(CreateRequest request);
    /// <summary>Deletes a stopped machine and its disk.</summary>
    Task DeleteAsync(string name);
    void Rename(string name, string? displayName);
    /// <summary>Reads the folder again (another process may have changed it).</summary>
    void Refresh();
}
