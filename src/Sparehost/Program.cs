using Sparehost.App.Demo;
using Sparehost.Engine;

namespace Sparehost.App;

public static class Program
{
    /// <summary>
    /// No arguments: the app. `--demo ...`: the app on made-up machines, for design pictures (see DemoOptions).
    /// Anything else is the command line, so one program is both.
    /// </summary>
    public static int Main(string[] args)
    {
        if (args.Length > 0 && args[0] == "--demo")
            return SparehostApplication.Run(DemoOptions.Parse(args[1..]));
        // GApplication's own switches (a desktop file or D-Bus may pass them) are not ours to read.
        if (args.All(arg => arg.StartsWith("--gapplication-", StringComparison.Ordinal))) return SparehostApplication.Run(null, args);
        // No clipboard: GTK's works only in a program with a main loop, and a machine's owner (`__run`) has none.
        return CommandLine.RunAsync(args).GetAwaiter().GetResult();
    }
}
