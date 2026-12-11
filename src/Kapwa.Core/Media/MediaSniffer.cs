namespace Kapwa.Core.Media;

public static class MediaSniffer
{
    public const long MaxBytes = 10_485_760;

    public static readonly IReadOnlyList<string> ContentTypes = ["image/jpeg", "image/png", "image/webp"];

    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    // The image type the bytes themselves show, or null when they are none of the accepted types.
    public static string? Detect(ReadOnlySpan<byte> bytes)
    {
        if (bytes.StartsWith<byte>([0xFF, 0xD8, 0xFF]))
        {
            return "image/jpeg";
        }

        if (bytes.StartsWith<byte>(PngSignature))
        {
            return "image/png";
        }

        if (bytes.Length >= 12 && bytes[..4].SequenceEqual("RIFF"u8) && bytes.Slice(8, 4).SequenceEqual("WEBP"u8))
        {
            return "image/webp";
        }

        return null;
    }

    // The type the bytes show, application/octet-stream when they are none of the recognised types.
    public static string DetectAny(ReadOnlySpan<byte> bytes)
    {
        if (Detect(bytes) is { } image)
        {
            return image;
        }

        if (bytes.StartsWith("%PDF-"u8))
        {
            return "application/pdf";
        }

        if (bytes.StartsWith("II*\0"u8) || bytes.StartsWith("MM\0*"u8))
        {
            return "image/tiff";
        }

        if (bytes.StartsWith("PK\u0003\u0004"u8))
        {
            return "application/zip";
        }

        return "application/octet-stream";
    }

    public static bool IsImage(string contentType) => ContentTypes.Contains(contentType);
}
