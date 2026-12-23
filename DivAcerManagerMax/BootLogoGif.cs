using System;
using System.IO;
using SkiaSharp;

namespace DivAcerManagerMax;

/// <summary>
///     Some Acer owners report a PC stuck on the boot logo after setting a GIF, so the GUI offers a still JPEG instead.
/// </summary>
public static class BootLogoGif
{
    /// <summary>
    ///     Goes by the content, like the daemon: a GIF named .jpg is still installed as a GIF.
    /// </summary>
    public static bool IsGif(string path)
    {
        using var file = File.OpenRead(path);
        var header = new byte[6];
        return file.ReadAtLeast(header, header.Length, false) == header.Length
               && (header.AsSpan().SequenceEqual("GIF87a"u8) || header.AsSpan().SequenceEqual("GIF89a"u8));
    }

    /// <summary>
    ///     Saves the first frame of a GIF as a JPEG of the same size, on black where the GIF is transparent.
    /// </summary>
    public static void ConvertToJpeg(string gifPath, string jpegPath)
    {
        using var frame = SKBitmap.Decode(gifPath) ?? throw new InvalidDataException("The GIF cannot be read");
        using var surface = SKSurface.Create(new SKImageInfo(frame.Width, frame.Height, SKColorType.Rgba8888, SKAlphaType.Opaque))
                            ?? throw new InvalidDataException("The GIF is too large to convert");
        surface.Canvas.Clear(SKColors.Black);
        surface.Canvas.DrawBitmap(frame, 0, 0);
        using var image = surface.Snapshot();
        using var jpeg = image.Encode(SKEncodedImageFormat.Jpeg, 95);
        using var output = File.Create(jpegPath);
        jpeg.SaveTo(output);
    }
}
