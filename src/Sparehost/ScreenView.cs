using Sparehost.Engine;
using Sparehost.Engine.Qemu;

namespace Sparehost.App;

/// <summary>
/// A machine's screen in the window: draws IScreen's newest picture at the right shape, and sends the keys and the pointer
/// back. It is a Gtk.Picture in a frame that keeps the picture's shape, so the picture's own size is the machine's screen.
/// </summary>
public sealed class ScreenView
{
    public Gtk.Widget Widget => frame;
    /// <summary>The keyboard came to the machine (true) or went back to the app.</summary>
    public event Action<bool>? KeyboardChanged;
    /// <summary>Ctrl+Alt was pressed and let go with nothing in between: the person wants the keyboard back.</summary>
    public event Action? KeyboardReleased;
    /// <summary>The first picture is on the screen.</summary>
    public event Action? FirstPicture;

    readonly Gtk.AspectFrame frame = Gtk.AspectFrame.New(0.5f, 0.5f, 1.6f, false);
    readonly Gtk.Picture picture = Gtk.Picture.New();
    readonly HashSet<int> held = [];
    IScreen? screen;
    InputPump? pump;
    Gdk.Texture? shown;
    byte[] buffer = [];
    PointerButtons buttons;
    int dirty, copying;
    bool ticking, first;
    int releaseStep;

    public ScreenView()
    {
        picture.ContentFit = Gtk.ContentFit.Fill;
        picture.CanShrink = true;
        picture.Focusable = true;
        picture.FocusOnClick = true;
        picture.Overflow = Gtk.Overflow.Hidden;
        picture.AddCssClass("machine-screen");
        frame.SetChild(picture);
        frame.Hexpand = frame.Vexpand = true;
        picture.OnMap += (_, _) => { Volatile.Write(ref dirty, 1); Wake(); };
        AddKeys();
        AddPointer();
    }

    public void Show(IScreen? next, string name)
    {
        if (ReferenceEquals(next, screen)) return;
        if (screen is not null) screen.Damaged -= Damaged;
        if (screen is IPointerShape before) before.ShapeChanged -= PointerChanged;
        LetGo();
        pump?.Dispose();
        screen = next;
        pump = next is null ? null : new InputPump(next);
        first = true;
        if (next is null) { Replace(null); return; }
        Ui.Name(picture, $"Screen of “{name}”");
        Ui.Describe(picture, "Keys go to the virtual machine while this has the keyboard. Press Ctrl and Alt together to take the keyboard back.");
        if (next.IsTouch) picture.AddCssClass("phone"); else picture.RemoveCssClass("phone");
        if (next is IPointerShape pointer) pointer.ShapeChanged += PointerChanged;
        ShowPointer();
        next.Damaged += Damaged;
        Damaged(0, 0, 0, 0);
    }

    public bool HasKeyboard => picture.HasFocus;
    public void TakeKeyboard() => picture.GrabFocus();

    /// <summary>Presses these keys together, as Send Keys does, and lets them go.</summary>
    public void Press(params int[] codes)
    {
        foreach (var code in codes) pump?.Key(code, true);
        foreach (var code in codes.Reverse()) pump?.Key(code, false);
    }

    // MARK: Drawing

    /// <summary>Raised on any thread, as often as the machine likes. Only notes that something changed.</summary>
    void Damaged(int x, int y, int width, int height)
    {
        if (Interlocked.Exchange(ref dirty, 1) == 0) Ui.Post(Wake);
    }

    /// <summary>Asks for one call at the window's next frame, so drawing never outruns the display.</summary>
    void Wake()
    {
        if (ticking || screen is null || !picture.GetMapped()) return;
        ticking = true;
        picture.AddTickCallback((_, _) => { ticking = false; Copy(); return false; });
    }

    /// <summary>Copies the picture on another thread, then shows it. One copy at a time: a slow one skips frames, not input.</summary>
    void Copy()
    {
        if (screen is not { } from || Interlocked.Exchange(ref copying, 1) == 1) return;
        Volatile.Write(ref dirty, 0);
        var scale = picture.ScaleFactor;
        int wantedWidth = picture.GetWidth() * scale, wantedHeight = picture.GetHeight() * scale;
        _ = Task.Run(() =>
        {
            Gdk.Texture? next = null;
            float ratio = 0;
            try
            {
                var (width, height) = from.CopyFrame(ref buffer);
                if (width > 0 && height > 0)
                {
                    ratio = (float)width / height;
                    (width, height) = Pixels.FitTo(buffer, width, height, wantedWidth, wantedHeight);
                    next = Pixels.Texture(buffer, width, height);
                }
            }
            catch (Exception e) when (e is Failure or ObjectDisposedException or IOException) { }   // it stopped meanwhile
            finally { Volatile.Write(ref copying, 0); }
            Ui.Post(() =>
            {
                if (!ReferenceEquals(from, screen)) { next?.Dispose(); return; }
                if (next is not null)
                {
                    if (Math.Abs(frame.Ratio - ratio) > 0.0005f) frame.Ratio = ratio;
                    Replace(next);
                    if (first) { first = false; FirstPicture?.Invoke(); }
                }
                if (Volatile.Read(ref dirty) == 1) Wake();
            });
        });
    }

    /// <summary>The old picture is let go at once: each is megabytes, and waiting for .NET to notice would fill the memory.</summary>
    void Replace(Gdk.Texture? next)
    {
        picture.SetPaintable(next);
        shown?.Dispose();
        shown = next;
    }

    // MARK: Keys

    const int LeftCtrl = 29, RightCtrl = 97, LeftAlt = 56;

    void AddKeys()
    {
        var keys = Gtk.EventControllerKey.New();
        keys.OnKeyPressed += (_, args) =>
        {
            var code = (int)args.Keycode - 8;   // Linux's own number for the key, whatever the layout
            if (code <= 0 || pump is null) return false;
            // F11 stays the app's, or a machine that fills the screen could never be left. Send Keys has it for the machine.
            if (code == 87) return false;
            // The system inside repeats a held key by itself.
            if (held.Add(code)) pump.Key(code, true);
            releaseStep = code is LeftCtrl or RightCtrl or LeftAlt && held.Contains(LeftAlt) && (held.Contains(LeftCtrl) || held.Contains(RightCtrl)) && held.Count == 2 ? 1 : 0;
            return true;
        };
        keys.OnKeyReleased += (_, args) =>
        {
            var code = (int)args.Keycode - 8;
            if (held.Remove(code)) pump?.Key(code, false);
            if (releaseStep == 1 && held.Count == 0) { releaseStep = 0; KeyboardReleased?.Invoke(); }
        };
        picture.AddController(keys);

        var focus = Gtk.EventControllerFocus.New();
        focus.OnEnter += (_, _) => KeyboardChanged?.Invoke(true);
        focus.OnLeave += (_, _) => { LetGo(); KeyboardChanged?.Invoke(false); };
        picture.AddController(focus);
    }

    /// <summary>Lets go of every key: the window lost the keyboard while some were down, and their release went elsewhere.</summary>
    void LetGo()
    {
        foreach (var code in held) pump?.Key(code, false);
        held.Clear();
        releaseStep = 0;
    }

    // MARK: Pointer

    void PointerChanged() => Ui.Post(ShowPointer);

    /// <summary>
    /// The machine's own pointer in the place of the computer's. When a machine doesn't say what it looks like, its picture
    /// holds the pointer already, and a second one on top would only trail behind; a phone has none.
    /// </summary>
    void ShowPointer()
    {
        if ((screen as IPointerShape)?.Shape is { Width: > 0, Height: > 0 } shape)
        {
            using var bytes = GLib.Bytes.New(shape.Pixels);
            using var texture = Gdk.MemoryTexture.New(shape.Width, shape.Height, Gdk.MemoryFormat.B8g8r8a8, bytes, (nuint)(shape.Width * 4));
            picture.SetCursor(Gdk.Cursor.NewFromTexture(texture, shape.HotX, shape.HotY, null));
        }
        else picture.SetCursorFromName(screen?.IsTouch == false ? "none" : "default");
    }

    void AddPointer()
    {
        var motion = Gtk.EventControllerMotion.New();
        motion.OnMotion += (_, args) => Move(args.X, args.Y);
        picture.AddController(motion);
        foreach (var (number, button) in new[] { (1u, PointerButtons.Left), (2u, PointerButtons.Middle), (3u, PointerButtons.Right) })
        {
            var click = Gtk.GestureClick.New();
            click.Button = number;
            click.OnPressed += (_, args) => { picture.GrabFocus(); buttons |= button; Move(args.X, args.Y); };
            click.OnReleased += (_, args) => { buttons &= ~button; Move(args.X, args.Y, lifted: true); };
            // Taken by the window (for example a move of the window itself): let go where it was.
            click.OnCancel += (_, _) => { if (buttons.HasFlag(button)) { buttons &= ~button; pump?.Pointer(lastX, lastY, buttons); } };
            picture.AddController(click);
        }
        var scroll = Gtk.EventControllerScroll.New(Gtk.EventControllerScrollFlags.BothAxes | Gtk.EventControllerScrollFlags.Discrete);
        scroll.OnScroll += (_, args) =>
        {
            int dx = (int)Math.Round(args.Dx), dy = (int)Math.Round(args.Dy);
            if (dx != 0 || dy != 0) pump?.Scroll(dx, dy);
            return true;
        };
        picture.AddController(scroll);
    }

    int lastX, lastY;

    /// <summary>From the widget's place to the machine's pixels. A finger that isn't on the glass is nowhere.</summary>
    void Move(double x, double y, bool lifted = false)
    {
        if (screen is not { } s || (s.IsTouch && buttons == 0 && !lifted)) return;
        int width = picture.GetWidth(), height = picture.GetHeight();
        if (width == 0 || height == 0 || s.Width == 0 || s.Height == 0) return;
        lastX = (int)Math.Clamp(x * s.Width / width, 0, s.Width - 1);
        lastY = (int)Math.Clamp(y * s.Height / height, 0, s.Height - 1);
        pump?.Pointer(lastX, lastY, s.IsTouch ? buttons & PointerButtons.Left : buttons);
    }

    /// <summary>The newest picture at its full size, as PNG.</summary>
    public static Task<byte[]> PictureAsync(IScreen screen) => Task.Run(() =>
    {
        byte[] pixels = [];
        var (width, height) = screen.CopyFrame(ref pixels);
        if (width == 0 || height == 0) throw new Failure("It has nothing on its screen yet.");
        using var texture = Pixels.Texture(pixels, width, height);
        using var png = texture.SaveToPngBytes();
        return png.GetRegionSpan<byte>(0, png.GetSize()).ToArray();
    });
}
