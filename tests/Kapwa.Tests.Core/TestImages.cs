using SkiaSharp;

namespace Kapwa.Tests.Core;

/// <summary>Stand-in images for the media tests.</summary>
public static class TestImages
{
    public static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    public static byte[] Png(int padding = 16) => [.. PngSignature, .. new byte[padding]];

    // A JPEG of the given size: SOI, an APP0 segment, an SOF0 frame header, padding bytes and EOI. It is not decodable, only readable by its header.
    public static byte[] Jpeg(int width, int height, int padding = 0) =>
    [
        0xFF, 0xD8,
        0xFF, 0xE0, 0x00, 0x10, (byte)'J', (byte)'F', (byte)'I', (byte)'F', 0x00, 0x01, 0x01, 0x00, 0x00, 0x01, 0x00, 0x01, 0x00, 0x00,
        0xFF, 0xC0, 0x00, 0x11, 0x08, (byte)(height >> 8), (byte)height, (byte)(width >> 8), (byte)width, 0x03,
        0x01, 0x22, 0x00, 0x02, 0x11, 0x01, 0x03, 0x11, 0x01,
        .. new byte[padding],
        0xFF, 0xD9,
    ];

    // A decodable image of the given size and format: a red top-left quadrant on white.
    public static byte[] Image(int width, int height, SKEncodedImageFormat format)
    {
        using SKBitmap bitmap = new(width, height);
        using SKCanvas canvas = new(bitmap);
        canvas.Clear(SKColors.White);
        using SKPaint red = new() { Color = SKColors.Red };
        canvas.DrawRect(0, 0, width / 2f, height / 2f, red);
        using SKImage image = SKImage.FromBitmap(bitmap);
        using SKData data = image.Encode(format, 95);
        return data.ToArray();
    }

    // The JPEG with an EXIF APP1 segment, holding only an orientation, after its first two bytes.
    public static byte[] WithExifOrientation(byte[] jpeg, ushort orientation) =>
    [
        .. jpeg[..2],
        0xFF, 0xE1, 0x00, 0x22,
        (byte)'E', (byte)'x', (byte)'i', (byte)'f', 0x00, 0x00,
        0x49, 0x49, 0x2A, 0x00, 0x08, 0x00, 0x00, 0x00,
        0x01, 0x00,
        0x12, 0x01, 0x03, 0x00, 0x01, 0x00, 0x00, 0x00, (byte)orientation, (byte)(orientation >> 8), 0x00, 0x00,
        0x00, 0x00, 0x00, 0x00,
        .. jpeg[2..],
    ];
}
