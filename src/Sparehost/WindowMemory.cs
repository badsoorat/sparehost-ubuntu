using System.Text.Json;

namespace Sparehost.App;

/// <summary>The window's size, kept in the state folder ($XDG_STATE_HOME/sparehost, or SPAREHOST_HOME for tests).</summary>
sealed record WindowMemory(int Width, int Height, bool Maximized)
{
    static string File
    {
        get
        {
            var home = Environment.GetEnvironmentVariable("SPAREHOST_HOME");
            if (!string.IsNullOrEmpty(home)) return Path.Combine(home, "window.json");
            var state = Environment.GetEnvironmentVariable("XDG_STATE_HOME");
            if (string.IsNullOrEmpty(state)) state = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "state");
            return Path.Combine(state, "sparehost", "window.json");
        }
    }

    public static WindowMemory Load()
    {
        try
        {
            if (JsonSerializer.Deserialize<WindowMemory>(System.IO.File.ReadAllText(File)) is { Width: >= 360, Height: >= 294 } kept) return kept;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
        return new(1080, 720, false);
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(File)!);
            System.IO.File.WriteAllText(File, JsonSerializer.Serialize(this));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }   // only a window's size
    }
}
