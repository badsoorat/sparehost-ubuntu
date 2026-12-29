namespace Sparehost.App.Demo;

/// <summary>
/// `sparehost --demo [--show PLACE] [--size WIDTHxHEIGHT] [--empty] [--no-android] [--terms]`: the app on made-up machines, the way to
/// take design pictures and to try the windows without making anything. PLACE: home, machine:NAME, settings:NAME,
/// new:ubuntu, new:windows, new:android, new:macos, new:ios, preferences, machines, about, shortcuts, delete:NAME, rename:NAME.
/// </summary>
public sealed record DemoOptions
{
    public bool Empty { get; init; }
    public bool NoAndroid { get; init; }
    /// <summary>Google's terms and Apple's notice have not been agreed to yet.</summary>
    public bool Terms { get; init; }
    public string? Show { get; init; }
    public (int Width, int Height)? Size { get; init; }

    public static DemoOptions Parse(string[] args)
    {
        var options = new DemoOptions();
        for (var i = 0; i < args.Length; i++)
        {
            options = args[i] switch
            {
                "--empty" => options with { Empty = true },
                "--no-android" => options with { NoAndroid = true },
                "--terms" => options with { Terms = true },
                "--show" when i + 1 < args.Length => options with { Show = args[++i] },
                "--size" when i + 1 < args.Length && args[++i].Split('x') is [var w, var h] && int.TryParse(w, out var width) && int.TryParse(h, out var height)
                    => options with { Size = (width, height) },
                _ => options,
            };
        }
        return options;
    }
}
