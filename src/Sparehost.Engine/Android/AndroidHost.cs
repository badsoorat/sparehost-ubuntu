using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using Sparehost.Engine.Qemu;

namespace Sparehost.Engine.Android;

/// <summary>What Google's emulator needs to know about this Linux computer. Another kind of host gets a class of its own like this one.</summary>
public static partial class AndroidHost
{
    /// <summary>Ubuntu's own adb (Google makes none for Arm computers with Linux), else the one Android Studio brought.</summary>
    public static string? Adb => LinuxHost.Find("adb") ?? (Path.Combine(AndroidSdk.Root, "platform-tools", "adb") is var own && File.Exists(own) ? own : null);

    internal static string? KvmProblem()
    {
        var mayUse = false;
        try { using var kvm = File.Open("/dev/kvm", FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite); mayUse = true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return LinuxHost.KvmProblem(File.Exists("/dev/kvm"), mayUse);
    }

    // MARK: Camera

    /// <summary>Said when Camera is turned on for a phone and this computer has none; null when it has one.</summary>
    public static string? CameraProblem => HasCamera ? null : "This computer has no camera, so the phone's camera shows Google's made-up room.";

    /// <summary>A camera makes several devices; the first of each (index 0) is the one with the picture.</summary>
    public static bool HasCamera
    {
        get
        {
            const string all = "/sys/class/video4linux";
            return Directory.Exists(all) && Directory.GetDirectories(all).Any(device => AndroidFolder.Text(Path.Combine(device, "index"))?.Trim() == "0" && File.Exists("/dev/" + Path.GetFileName(device)));
        }
    }

    // MARK: Graphics

    /// <summary>
    /// How the phone's pictures are drawn: by this computer's graphics chip ("host") when it has a real one, else by the
    /// processor. A virtual machine's made-up chip counts as none. The second is tried when the emulator can't start with the first.
    /// </summary>
    public static IReadOnlyList<string> Graphics()
    {
        const string all = "/sys/class/drm";
        var drivers = !Directory.Exists(all) ? [] : Directory.GetDirectories(all, "renderD*")
            .Select(chip => Path.GetFileName(new DirectoryInfo(Path.Combine(chip, "device", "driver")).ResolveLinkTarget(returnFinalTarget: true)?.FullName ?? ""));
        return Graphics(drivers);
    }
    internal static IReadOnlyList<string> Graphics(IEnumerable<string> drivers) => drivers.Any(IsReal) ? ["host", Software] : [Software];
    internal const string Software = "swiftshader";
    static bool IsReal(string driver) => driver.Length > 0 && !driver.StartsWith("virtio", StringComparison.Ordinal) && driver is not ("vmwgfx" or "qxl" or "bochs-drm" or "vkms" or "vgem" or "hyperv_drm" or "vboxvideo" or "simple-framebuffer");

    // MARK: Ports

    /// <summary>Whether nothing on this computer listens on a port of 127.0.0.1.</summary>
    public static bool IsFree(int port)
    {
        using var probe = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        try { probe.Connect(IPAddress.Loopback, port); return false; }
        catch (SocketException) { return true; }
    }
    /// <summary>A port for the emulator's control line: whatever Linux has free.</summary>
    public static int AnyFreePort()
    {
        using var probe = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        probe.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        return ((IPEndPoint)probe.LocalEndPoint!).Port;
    }

    // MARK: The running emulator

    static string SessionFolder => Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR") is { Length: > 0 } folder && Directory.Exists(folder) ? folder : "/tmp";

    /// <summary>
    /// The password of a running emulator's control line, new at each start: the emulator writes it in a file only this account
    /// can read, one for each running emulator (in the session's own folder, else in ~/.android).
    /// </summary>
    internal static string? ControlToken(int port)
    {
        string[] places = [SessionFolder, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".android")];
        foreach (var folder in places.Select(place => Path.Combine(place, "avd", "running")).Where(Directory.Exists))
            foreach (var file in Directory.GetFiles(folder, "pid_*.ini"))
            {
                var values = AndroidEmulator.Values(AndroidFolder.Text(file) ?? "");
                if (values.GetValueOrDefault("grpc.port") == $"{port}" && values.GetValueOrDefault("grpc.token") is { Length: > 0 } token) return token;
            }
        return null;
    }

    /// <summary>
    /// Where the emulator puts the phone's picture for Sparehost to read: in memory (/dev/shm), never on the disk. Asked for once
    /// the phone's port is known to be free, so an older file for the same port was left by a Sparehost that was killed; it goes.
    /// </summary>
    internal static string PictureFile(string serial, string folder = "/dev/shm")
    {
        if (!Directory.Exists(folder)) folder = Path.GetTempPath();
        foreach (var old in Directory.EnumerateFiles(folder, $"sparehost-*-{serial}.screen"))
            try { File.Delete(old); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return Path.Combine(folder, $"sparehost-{Environment.ProcessId}-{serial}.screen");
    }

    /// <summary>
    /// Starts the emulator on a thread that stays as long as it runs (LinuxHost.Launch says why). Its messages go into the
    /// machine's emulator.log, for this person only. The task ends when it has ended.
    /// </summary>
    internal static async Task<(Process Process, Task Ended)> LaunchAsync(string emulator, IEnumerable<string> arguments, string avdHome, string folder)
    {
        const string log = "emulator.log";
        File.Delete(Path.Combine(folder, log));
        await using (File.Open(Path.Combine(folder, log), Private.NewFile)) { }
        var start = LinuxHost.Launch(emulator, arguments, folder, log);
        foreach (var (key, value) in AndroidSdk.Surroundings()) start.Environment[key] = value;
        start.Environment["ANDROID_AVD_HOME"] = avdHome;
        var process = new Process { StartInfo = start };
        TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously), ended = new(TaskCreationOptions.RunContinuationsAsynchronously);
        new Thread(() =>
        {
            try { process.Start(); }
            catch (Exception e) { started.TrySetException(new Failure("Android didn't start. " + e.Message)); ended.TrySetResult(); return; }
            started.TrySetResult();
            process.WaitForExit();
            ended.TrySetResult();
        }) { IsBackground = true, Name = "sparehost.emulator" }.Start();
        await started.Task;
        return (process, ended.Task);
    }

    /// <summary>Asks a program to end, so the emulator can close its files.</summary>
    internal static void AskToEnd(int process) => Signal(process, 15);
    internal static void End(int process) => Signal(process, 9);
    [LibraryImport("libc", EntryPoint = "kill")] private static partial int Signal(int process, int number);

    /// <summary>The program behind a process number, or null when it isn't running.</summary>
    internal static string? ProgramOf(int process)
    {
        try { return File.ResolveLinkTarget($"/proc/{process}/exe", returnFinalTarget: false)?.FullName; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>
    /// The emulator takes a folder for Google's only if it holds "platform-tools". adb is Ubuntu's here, so a missing one is
    /// made, with a link to it.
    /// </summary>
    internal static void PrepareSdk(string adb)
    {
        Directory.CreateDirectory(Path.Combine(AndroidSdk.Root, "platforms"));
        var tools = Path.Combine(AndroidSdk.Root, "platform-tools");
        if (Directory.Exists(tools)) return;
        Directory.CreateDirectory(tools);
        File.CreateSymbolicLink(Path.Combine(tools, "adb"), adb);
    }

    /// <summary>
    /// adb's own helper program, started by itself: it stays behind, as it does for any tool. It also makes this account's adb
    /// key, which the emulator gives to a phone at its first start; without it the phone refuses adb.
    /// </summary>
    internal static Task StartAdbAsync(string adb, CancellationToken cancel) =>
        AndroidSdk.RunAsync("/bin/sh", ["-c", "exec \"$1\" start-server > /dev/null 2>&1", "sh", adb], 30, cancel);
}
