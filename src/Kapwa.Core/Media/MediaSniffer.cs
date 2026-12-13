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

    // The width and height a JPEG's first frame header gives, or null when the bytes are not a JPEG,
    // the header is cut off or gives a zero size, or no frame header comes before the scan.
    public static (int Width, int Height)? JpegSize(ReadOnlySpan<byte> bytes)
    {
        if (!bytes.StartsWith<byte>([0xFF, 0xD8]))
        {
            return null;
        }

        int i = 2;
        while (i < bytes.Length)
        {
            if (bytes[i] != 0xFF)
            {
                return null;
            }

            while (i < bytes.Length && bytes[i] == 0xFF)
            {
                i++;
            }

            if (i >= bytes.Length)
            {
                return null;
            }

            byte marker = bytes[i++];
            if (marker == 0x01 || marker is >= 0xD0 and <= 0xD7)
            {
                continue;
            }

            if (marker == 0xDA || marker == 0xD9 || i + 2 > bytes.Length)
            {
                return null;
            }

            int length = (bytes[i] << 8) | bytes[i + 1];
            if (length < 2 || i + length > bytes.Length)
            {
                return null;
            }

            if (marker is >= 0xC0 and <= 0xCF && marker is not (0xC4 or 0xC8 or 0xCC))
            {
                if (length < 7)
                {
                    return null;
                }

                int height = (bytes[i + 3] << 8) | bytes[i + 4];
                int width = (bytes[i + 5] << 8) | bytes[i + 6];
                return height == 0 || width == 0 ? null : (width, height);
            }

            i += length;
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
