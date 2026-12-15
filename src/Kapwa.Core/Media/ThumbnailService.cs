using Kapwa.Core.Writes;

using SkiaSharp;

namespace Kapwa.Core.Media;

// Makes, keeps and serves the small WebP of a stored image. The cache can be deleted at any time: the next request makes it again.
public sealed class ThumbnailService(IMediaStorage storage, StorageFolders folders, long maxPixels = 100_000_000)
{
    // The longer edge of the small thumbnail and the WebP quality it is encoded at.
    private const int SmallEdge = 320;
    private const int Quality = 75;

    // Decoding and encoding are bounded to about one image per CPU core.
    private readonly SemaphoreSlim _generation = new(Environment.ProcessorCount);

    // The kept thumbnail, made first when there is none; null when the type has no thumbnail or the image cannot have one.
    public async Task<Stream?> OpenSmallAsync(string sha256, string contentType, CancellationToken ct)
    {
        if (!MediaSniffer.ContentTypes.Contains(contentType))
        {
            return null;
        }

        string folder = Path.Combine(folders.CachePath, "thumbnails", sha256[..2]);
        string kept = Path.Combine(folder, $"{sha256}-small.webp");
        string failed = Path.Combine(folder, $"{sha256}-small.failed");

        if (File.Exists(kept))
        {
            return OpenKept(kept);
        }

        if (File.Exists(failed))
        {
            return null;
        }

        await _generation.WaitAsync(ct);
        try
        {
            // Another request may have finished while this one waited.
            if (File.Exists(kept))
            {
                return OpenKept(kept);
            }

            if (File.Exists(failed))
            {
                return null;
            }

            using Stream original = storage.OpenRead(sha256)
                ?? throw new WriteRejectedException("media_missing", "The file for this media is no longer stored.");

            byte[]? webp = Make(original);
            Directory.CreateDirectory(folder);
            if (webp is null)
            {
                File.WriteAllBytes(failed, []);
                return null;
            }

            string temporary = Path.Combine(folder, $"{sha256}-small.{Guid.NewGuid():N}.tmp");
            try
            {
                await File.WriteAllBytesAsync(temporary, webp, ct);
                try
                {
                    File.Move(temporary, kept);
                }
                catch (IOException) when (File.Exists(kept))
                {
                    // Another request got there first, and its file stays.
                }
            }
            finally
            {
                File.Delete(temporary);
            }

            return OpenKept(kept);
        }
        finally
        {
            _generation.Release();
        }
    }

    private static FileStream OpenKept(string path) => new(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, useAsync: true);

    // The encoded thumbnail, or null when the image is too large, cannot be decoded, or decodes only in part.
    private byte[]? Make(Stream original)
    {
        using SKCodec? codec = SKCodec.Create(original);
        if (codec is null)
        {
            return null;
        }

        SKImageInfo info = codec.Info;
        if (info.Width <= 0 || info.Height <= 0 || (long)info.Width * info.Height > maxPixels)
        {
            return null;
        }

        SKEncodedOrigin origin = codec.EncodedOrigin;
        bool turned = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        int longer = Math.Max(info.Width, info.Height);

        // The size the stored pixels are shrunk to, before the orientation turns them.
        (int Width, int Height) target = longer <= SmallEdge
            ? (info.Width, info.Height)
            : info.Width >= info.Height
                ? (SmallEdge, Math.Max(1, (int)Math.Round((double)info.Height * SmallEdge / info.Width, MidpointRounding.AwayFromZero)))
                : (Math.Max(1, (int)Math.Round((double)info.Width * SmallEdge / info.Height, MidpointRounding.AwayFromZero)), SmallEdge);

        SKSizeI decoded = DecodeSize(codec, target.Width, target.Height);
        SKImageInfo decodedInfo = new(Math.Max(1, decoded.Width), Math.Max(1, decoded.Height), SKColorType.Rgba8888, SKAlphaType.Premul);

        using SKBitmap bitmap = new(decodedInfo);
        if (codec.GetPixels(decodedInfo, bitmap.GetPixels()) != SKCodecResult.Success)
        {
            return null;
        }

        using SKBitmap? resized = decodedInfo.Width == target.Width && decodedInfo.Height == target.Height
            ? null
            : bitmap.Resize(new SKImageInfo(target.Width, target.Height, SKColorType.Rgba8888, SKAlphaType.Premul), new SKSamplingOptions(SKCubicResampler.Mitchell));
        if (resized is null && (decodedInfo.Width != target.Width || decodedInfo.Height != target.Height))
        {
            return null;
        }

        SKBitmap upright = resized ?? bitmap;
        int width = turned ? target.Height : target.Width;
        int height = turned ? target.Width : target.Height;

        using SKBitmap canvasBitmap = new(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (SKCanvas canvas = new(canvasBitmap))
        {
            canvas.Clear(SKColors.Transparent);
            canvas.SetMatrix(OrientationMatrix(origin, target.Width, target.Height));
            using SKImage uprightImage = SKImage.FromBitmap(upright);
            canvas.DrawImage(uprightImage, 0, 0, new SKSamplingOptions(SKFilterMode.Nearest));
        }

        using SKImage image = SKImage.FromBitmap(canvasBitmap);
        using SKData data = image.Encode(SKEncodedImageFormat.Webp, Quality);
        return data?.ToArray();
    }

    // The size the codec decodes at for a thumbnail of the given size: the smallest it can shrink to while decoding that is still
    // no smaller than the thumbnail, so the resize after only ever shrinks. A JPEG shrinks in eighths and snaps to the nearest one,
    // which can fall below the thumbnail, so the scale asked for is raised until the answer covers it; full size always does.
    public static SKSizeI DecodeSize(SKCodec codec, int width, int height)
    {
        SKImageInfo info = codec.Info;
        float scale = Math.Max((float)width / info.Width, (float)height / info.Height);
        for (; scale < 1f; scale += 1f / 16)
        {
            SKSizeI size = codec.GetScaledDimensions(scale);
            if (size.Width >= width && size.Height >= height)
            {
                return size;
            }
        }

        return new SKSizeI(info.Width, info.Height);
    }

    // Maps the pixels of a w by h image onto the canvas the orientation says they belong on.
    private static SKMatrix OrientationMatrix(SKEncodedOrigin origin, int w, int h) => origin switch
    {
        SKEncodedOrigin.TopRight => new SKMatrix(-1, 0, w, 0, 1, 0, 0, 0, 1),
        SKEncodedOrigin.BottomRight => new SKMatrix(-1, 0, w, 0, -1, h, 0, 0, 1),
        SKEncodedOrigin.BottomLeft => new SKMatrix(1, 0, 0, 0, -1, h, 0, 0, 1),
        SKEncodedOrigin.LeftTop => new SKMatrix(0, 1, 0, 1, 0, 0, 0, 0, 1),
        SKEncodedOrigin.RightTop => new SKMatrix(0, -1, h, 1, 0, 0, 0, 0, 1),
        SKEncodedOrigin.RightBottom => new SKMatrix(0, -1, h, -1, 0, w, 0, 0, 1),
        SKEncodedOrigin.LeftBottom => new SKMatrix(0, 1, 0, -1, 0, w, 0, 0, 1),
        _ => SKMatrix.Identity,
    };
}
