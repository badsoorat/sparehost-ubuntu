namespace Sparehost.App;

/// <summary>Plain arithmetic on 4-byte pixels, done off the main loop.</summary>
public static class Pixels
{
    /// <summary>
    /// Halves a picture in both directions, averaging each 2 x 2 block, in place. A phone's screen is shown at a third of its
    /// size: letting the graphics card skip pixels makes its text jagged, so the picture is halved first.
    /// </summary>
    public static (int Width, int Height) Halve(byte[] pixels, int width, int height)
    {
        int w = width / 2, h = height / 2;
        for (var y = 0; y < h; y++)
        {
            int above = y * 2 * width * 4, below = above + width * 4, to = y * w * 4;
            for (var x = 0; x < w; x++, above += 8, below += 8, to += 4)
                for (var c = 0; c < 4; c++)
                    pixels[to + c] = (byte)((pixels[above + c] + pixels[above + c + 4] + pixels[below + c] + pixels[below + c + 4] + 2) >> 2);
        }
        return (w, h);
    }

    /// <summary>Halves until it is less than twice the wanted size.</summary>
    public static (int Width, int Height) FitTo(byte[] pixels, int width, int height, int wantedWidth, int wantedHeight)
    {
        while (wantedWidth > 0 && wantedHeight > 0 && width >= wantedWidth * 2 && height >= wantedHeight * 2)
            (width, height) = Halve(pixels, width, height);
        return (width, height);
    }

    /// <summary>A texture GTK can draw. Its bytes are copied, so the buffer may be used again. Dispose it when it is replaced.</summary>
    public static Gdk.Texture Texture(byte[] pixels, int width, int height)
    {
        using var bytes = GLib.Bytes.New(pixels.AsSpan(0, width * height * 4));
        return Gdk.MemoryTexture.New(width, height, Gdk.MemoryFormat.B8g8r8x8, bytes, (nuint)(width * 4));
    }
}
