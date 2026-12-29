using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Sparehost.Engine;

/// <summary>This same program, run again as another process: a setup (`create`), or the owner of a machine started from a terminal.</summary>
internal sealed record OwnProgram(string File, IReadOnlyList<string> Before)
{
    public static OwnProgram Current
    {
        get
        {
            var path = Environment.ProcessPath ?? throw new Failure("Sparehost can't find its own program.");
            // Run as `dotnet sparehost.dll` while developing: the program is dotnet, and the first word is the dll.
            return Path.GetFileNameWithoutExtension(path) == "dotnet" ? new(path, [Path.GetFullPath(Environment.GetCommandLineArgs()[0])]) : new(path, []);
        }
    }

    public ProcessStartInfo Command(Store store, IEnumerable<string> arguments)
    {
        var info = new ProcessStartInfo(File) { UseShellExecute = false };
        foreach (var word in Before.Concat(arguments)) info.ArgumentList.Add(word);
        info.Environment["SPAREHOST_HOME"] = store.Root;
        return info;
    }

    /// <summary>
    /// The same, reading nothing and writing to a log (added to). The shell opens the log and then becomes the program, because
    /// .NET keeps copies of the output it was started with: redirected later, it would hold the caller's pipe open for as long as
    /// it runs, and `sparehost start NAME | anything` would never end.
    /// </summary>
    public ProcessStartInfo CommandInto(string log, Store store, IEnumerable<string> arguments)
    {
        var direct = Command(store, arguments);
        if (OperatingSystem.IsWindows()) return direct;   // a detached process there gets its handles from CreateProcess
        var info = new ProcessStartInfo("/bin/sh") { UseShellExecute = false };
        foreach (var word in (string[])["-c", "log=$1; shift; exec \"$@\" </dev/null >>\"$log\" 2>&1", "sh", log, direct.FileName, .. direct.ArgumentList]) info.ArgumentList.Add(word);
        info.Environment["SPAREHOST_HOME"] = store.Root;
        return info;
    }
}

/// <summary>
/// What a process needs from the system to live on by itself. Linux only for now. Windows needs its own: a detached process
/// (CREATE_NO_WINDOW with redirected handles) and a named event to ask a setup to stop, as it has no signals.
/// </summary>
internal static partial class Processes
{
    /// <summary>In a session of its own, closing the terminal or pressing Ctrl+C there doesn't reach this process.</summary>
    public static void LeaveTerminal() { if (!OperatingSystem.IsWindows()) setsid(); }

    /// <summary>Asks a process to end by itself (SIGTERM).</summary>
    public static void AskToEnd(int process) { if (!OperatingSystem.IsWindows()) kill(process, 15); }

    [LibraryImport("libc")] private static partial int setsid();
    [LibraryImport("libc")] private static partial int kill(int process, int signal);
}
