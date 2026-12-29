using Sparehost.Engine;

namespace Sparehost.App.Demo;

/// <summary>
/// A made-up machine's screen: a quiet moving picture, 20 times a second, with everything it was sent written on it. It
/// shows that drawing, the pointer, the wheel and keys all arrive where they should.
/// </summary>
sealed class DemoScreen : IScreen, IDisposable
{
    readonly GuestOS os;
    readonly object gate = new();
    readonly Timer timer;
    readonly HashSet<int> down = [];
    readonly List<(double X, double Y, long At)> touches = [];
    byte[] frame;
    string typed = "", lastKeys = "none yet", lastTouch = "none yet";
    int px, py, wheel, step;
    PointerButtons buttons;
    bool painting;

    public DemoScreen(GuestOS os)
    {
        this.os = os;
        (Width, Height) = os == GuestOS.Android ? (1080, 2400) : (1280, 800);
        (px, py) = (Width / 2, Height / 3);
        frame = new byte[Width * Height * 4];
        Paint();
        timer = new Timer(_ => Tick(), null, 50, 50);
    }

    public int Width { get; }
    public int Height { get; }
    public bool IsTouch => os == GuestOS.Android;
    public event Action<int, int, int, int>? Damaged;

    public (int Width, int Height) CopyFrame(ref byte[] into)
    {
        lock (gate)
        {
            if (into.Length < frame.Length) into = new byte[frame.Length];
            frame.CopyTo(into, 0);
        }
        return (Width, Height);
    }

    public void Pointer(int x, int y, PointerButtons now)
    {
        lock (down)
        {
            if (IsTouch && now != 0)
            {
                touches.Add((x, y, Environment.TickCount64));
                lastTouch = $"{x}, {y}";
            }
            (px, py, buttons) = (x, y, now);
        }
    }

    public void Scroll(int dx, int dy) { lock (down) wheel += dy; }

    public void Key(int code, bool pressed)
    {
        lock (down)
        {
            if (!pressed) { down.Remove(code); return; }
            down.Add(code);
            lastKeys = string.Join(" + ", down.OrderBy(c => c is 29 or 97 or 42 or 54 or 56 or 100 or 125 ? 0 : 1).Select(DemoKeys.Name));
            var shift = down.Contains(42) || down.Contains(54);
            if (down.Overlaps([29, 97, 56, 125])) return;
            if (code == 14) typed = typed.Length > 0 ? typed[..^1] : "";
            else if (code == 28) typed = "";
            else if (DemoKeys.Letter(code, shift) is { } c) typed += c;
            if (typed.Length > 34) typed = typed[^34..];
        }
    }

    public Task TypeAsync(string text, CancellationToken cancel = default) { lock (down) typed += text; return Task.CompletedTask; }

    void Tick()
    {
        if (painting) return;
        painting = true;
        try { step++; Paint(); } finally { painting = false; }
        Damaged?.Invoke(0, 0, Width, Height);
    }

    void Paint()
    {
        using var surface = new Cairo.ImageSurface(Cairo.Format.Argb32, Width, Height);
        using (var c = new Cairo.Context(surface))
        {
            Backdrop(c);
            lock (down) if (IsTouch) Phone(c); else Desktop(c);
        }
        surface.Flush();
        lock (gate) surface.GetData().CopyTo(frame);
    }

    // Blues and greens for one system, warm for another, so cards are told apart at a glance.
    void Backdrop(Cairo.Context c)
    {
        var (r, g, b) = os switch { GuestOS.Windows => (0.10, 0.32, 0.55), GuestOS.Android => (0.13, 0.36, 0.34), _ => (0.33, 0.20, 0.42) };
        c.SetSourceRgb(r, g, b);
        c.Paint();
        for (var i = 0; i < 5; i++)
        {
            var t = step / 90.0 + i * 1.3;
            double x = Width * (0.5 + 0.42 * Math.Sin(t * 0.7 + i)), y = Height * (0.5 + 0.38 * Math.Cos(t * 0.5 + i * 2));
            c.SetSourceRgba(1, 1, 1, 0.05 + i * 0.012);
            c.Arc(x, y, Math.Max(Width, Height) * (0.16 + i * 0.05), 0, Math.Tau);
            c.Fill();
        }
    }

    static void Rounded(Cairo.Context c, double x, double y, double w, double h, double r)
    {
        c.NewSubPath();
        c.Arc(x + w - r, y + r, r, -Math.PI / 2, 0);
        c.Arc(x + w - r, y + h - r, r, 0, Math.PI / 2);
        c.Arc(x + r, y + h - r, r, Math.PI / 2, Math.PI);
        c.Arc(x + r, y + r, r, Math.PI, Math.PI * 1.5);
        c.ClosePath();
    }

    static void Text(Cairo.Context c, string text, double x, double y, double size, bool bold = false, double grey = 0.15)
    {
        c.SelectFontFace("Sans", Cairo.FontSlant.Normal, bold ? Cairo.FontWeight.Bold : Cairo.FontWeight.Normal);
        c.SetFontSize(size);
        c.SetSourceRgb(grey, grey, grey);
        c.MoveTo(x, y);
        c.ShowText(text);
    }

    void Desktop(Cairo.Context c)
    {
        c.SetSourceRgba(0, 0, 0, 0.45);
        c.Rectangle(0, 0, Width, 34);
        c.Fill();
        Text(c, "Demo Screen", 16, 23, 15, true, 1);
        Text(c, DateTime.Now.ToString("HH:mm:ss"), Width / 2 - 32, 23, 15, false, 1);

        double x = 300, y = 180, w = 680, h = 400;
        c.SetSourceRgba(0, 0, 0, 0.18);
        Rounded(c, x - 4, y + 4, w + 8, h + 6, 16);
        c.Fill();
        c.SetSourceRgb(0.98, 0.98, 0.98);
        Rounded(c, x, y, w, h, 14);
        c.Fill();
        Text(c, "This picture is made up", x + 32, y + 56, 26, true);
        Text(c, "It shows what reaches the virtual machine.", x + 32, y + 86, 17, false, 0.4);
        string[] names = ["Typed", "Keys", "Pointer", "Buttons", "Wheel"];
        string[] values = [typed.Length == 0 ? "" : typed, lastKeys, $"{px}, {py}", buttons == 0 ? "none" : buttons.ToString(), wheel.ToString()];
        for (var i = 0; i < names.Length; i++)
        {
            Text(c, names[i], x + 32, y + 146 + i * 46, 18, false, 0.42);
            Text(c, values[i], x + 150, y + 146 + i * 46, 20, true);
        }
        // Where typing goes.
        if (step / 10 % 2 == 0)
        {
            c.SelectFontFace("Sans", Cairo.FontSlant.Normal, Cairo.FontWeight.Bold);
            c.SetFontSize(20);
            c.TextExtents(typed, out var size);
            c.SetSourceRgb(0.2, 0.2, 0.2);
            c.Rectangle(x + 152 + size.XAdvance, y + 129, 2, 22);
            c.Fill();
        }
        // The machine's own pointer: it is part of the picture.
        c.MoveTo(px, py);
        c.LineTo(px, py + 20);
        c.LineTo(px + 5, py + 15);
        c.LineTo(px + 14, py + 14);
        c.ClosePath();
        c.SetSourceRgb(0.05, 0.05, 0.05);
        c.FillPreserve();
        c.SetSourceRgb(1, 1, 1);
        c.LineWidth = 1.5;
        c.Stroke();
    }

    void Phone(Cairo.Context c)
    {
        Text(c, DateTime.Now.ToString("HH:mm"), 70, 90, 44, true, 1);
        Text(c, DateTime.Now.ToString("HH:mm"), 250, 520, 220, false, 1);
        Text(c, "Demo Screen", 360, 610, 56, false, 0.92);
        c.SetSourceRgba(1, 1, 1, 0.92);
        Rounded(c, 80, 760, 920, 420, 60);
        c.Fill();
        Text(c, "Touch", 140, 860, 44, false, 0.42);
        Text(c, lastTouch, 380, 860, 48, true);
        Text(c, "Keys", 140, 980, 44, false, 0.42);
        Text(c, lastKeys, 380, 980, 48, true);
        Text(c, "Typed", 140, 1100, 44, false, 0.42);
        Text(c, typed.Length > 18 ? typed[^18..] : typed, 380, 1100, 48, true);
        for (var i = 0; i < 12; i++)
        {
            c.SetSourceRgba(1, 1, 1, 0.16 + i % 4 * 0.07);
            c.Arc(195 + i % 4 * 230, 1500 + i / 4 * 250, 82, 0, Math.Tau);
            c.Fill();
        }
        var now = Environment.TickCount64;
        touches.RemoveAll(t => now - t.At > 700);
        foreach (var (x, y, at) in touches)
        {
            c.SetSourceRgba(1, 1, 1, 0.5 * (1 - (now - at) / 700.0));
            c.Arc(x, y, 50, 0, Math.Tau);
            c.Fill();
        }
    }

    public void Dispose() => timer.Dispose();
}

/// <summary>Names and letters for the keys the demo screen writes out (a US keyboard).</summary>
static class DemoKeys
{
    const string Row1 = "1234567890-=", Row2 = "qwertyuiop[]", Row3 = "asdfghjkl;'`", Row4 = "zxcvbnm,./";
    const string Up1 = "!@#$%^&*()_+", Up3 = "ASDFGHJKL:\"~", Up4 = "ZXCVBNM<>?";

    public static char? Letter(int code, bool shift) => code switch
    {
        >= 2 and <= 13 => (shift ? Up1 : Row1)[code - 2],
        >= 16 and <= 27 => shift ? (code < 26 ? char.ToUpperInvariant(Row2[code - 16]) : "{}"[code - 26]) : Row2[code - 16],
        >= 30 and <= 41 => (shift ? Up3 : Row3)[code - 30],
        >= 44 and <= 53 => (shift ? Up4 : Row4)[code - 44],
        57 => ' ',
        _ => null,
    };

    public static string Name(int code) => code switch
    {
        1 => "Esc", 14 => "Backspace", 15 => "Tab", 28 => "Enter", 29 or 97 => "Ctrl", 42 or 54 => "Shift", 56 or 100 => "Alt", 57 => "Space",
        87 => "F11", 103 => "Up", 105 => "Left", 106 => "Right", 108 => "Down", 111 => "Delete", 116 => "Lock", 125 => "Super",
        158 => "Back", 172 => "Home", 580 => "Recents",
        _ => Letter(code, true)?.ToString() ?? $"Key {code}",
    };
}
