using Sparehost.Engine;

namespace Sparehost.App;

/// <summary>
/// The computer's clipboard through GTK: text, and pictures as PNG. GTK's clipboard belongs to the main loop, so every call
/// hops there and back; the engine may call from any thread. Copied files are left alone: they never cross.
/// </summary>
public sealed class GtkHostClipboard : IHostClipboard
{
    readonly Gdk.Clipboard clipboard = Gdk.Display.GetDefault()?.GetClipboard() ?? throw new Failure("There is no screen here to share a clipboard with.");
    bool writing;

    public event Action? Copied;

    /// <summary>Made on the main loop.</summary>
    public GtkHostClipboard() => clipboard.OnChanged += (_, _) =>
    {
        if (writing) return;
        // Telling the engine may take it a moment; the main loop doesn't wait for it.
        if (Copied is { } tell) _ = Task.Run(tell);
    };

    public Task<ClipboardContent?> ReadAsync(CancellationToken cancel = default) => OnMain<ClipboardContent?>(async () =>
    {
        var formats = clipboard.GetFormats();
        if (formats.ContainMimeType("text/uri-list") || formats.ContainMimeType("x-special/gnome-copied-files")) return null;
        string? text = null;
        byte[]? png = null;
        if (formats.ContainGtype(Gdk.Texture.GetGType()) || (formats.GetMimeTypes(out _) ?? []).Any(type => type.StartsWith("image/", StringComparison.Ordinal)))
        {
            using var texture = await ReadTexture();
            if (texture is not null) png = await Task.Run(() => { using var bytes = texture.SaveToPngBytes(); return bytes.GetRegionSpan<byte>(0, bytes.GetSize()).ToArray(); }, cancel);
        }
        if (formats.ContainMimeType("text/plain;charset=utf-8") || formats.ContainMimeType("text/plain") || formats.ContainGtype(GObject.Type.String))
            text = await clipboard.ReadTextAsync();
        return text is null && png is null ? null : new ClipboardContent(text, png);
    }, cancel);

    public Task WriteAsync(ClipboardContent content, CancellationToken cancel = default) => OnMain(() =>
    {
        // "changed" is raised while the content is set, so this is enough to tell our own copy from the person's.
        writing = true;
        try
        {
            if (content.Png is { } png)
            {
                using var bytes = GLib.Bytes.New(png);
                using var texture = Gdk.Texture.NewFromBytes(bytes);
                clipboard.SetTexture(texture);
            }
            else if (content.Text is { } text) clipboard.SetText(text);
        }
        finally { writing = false; }
        return Task.FromResult(true);
    }, cancel);

    /// <summary>Gir.Core has no ready-made call for pictures, only the two halves of GTK's own.</summary>
    Task<Gdk.Texture?> ReadTexture()
    {
        var done = new TaskCompletionSource<Gdk.Texture?>();
        // The handler keeps itself alive until GTK has called it once.
        var handler = new Gio.Internal.AsyncReadyCallbackAsyncHandler((_, result, _) =>
        {
            try { done.TrySetResult(clipboard.ReadTextureFinish(result)); }
            catch (Exception e) { done.TrySetException(e); }
        });
        Gdk.Internal.Clipboard.ReadTextureAsync(clipboard.Handle.DangerousGetHandle(), 0, handler.NativeCallback, 0);
        return done.Task;
    }

    static Task<T> OnMain<T>(Func<Task<T>> work, CancellationToken cancel)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (cancel.IsCancellationRequested) return Task.FromCanceled<T>(cancel);
        var stop = cancel.Register(() => done.TrySetCanceled(cancel));
        Ui.Post(async () =>
        {
            try { done.TrySetResult(await work()); }
            catch (Exception e) { done.TrySetException(e is Failure ? e : new Failure($"The clipboard couldn't be used: {e.Message}")); }
            finally { stop.Dispose(); }
        });
        return done.Task;
    }
}
