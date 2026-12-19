using System.Security.Cryptography;

using Kapwa.Core.Media;
using Kapwa.Core.Writes;

using SkiaSharp;

using Xunit;

namespace Kapwa.Tests.Unit;

public class ThumbnailServiceTests
{
    private sealed record Setup(ThumbnailService Service, LocalDiskMediaStorage Storage, StorageFolders Folders);

    private static Setup NewSetup(long maxPixels = 100_000_000)
    {
        StorageFolders folders = StorageFolders.Resolve(TestPaths.NewStoragePath(), null, null);
        LocalDiskMediaStorage storage = new(folders.MediaPath);
        return new Setup(new ThumbnailService(storage, folders, maxPixels), storage, folders);
    }

    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    private static async Task<string> StoreAsync(Setup setup, byte[] bytes, CancellationToken ct)
    {
        string hash = Hash(bytes);
        await setup.Storage.SaveAsync(hash, bytes, ct);
        return hash;
    }

    private static string ShardOf(Setup setup, string hash) => Path.Combine(setup.Folders.CachePath, "thumbnails", hash[..2]);

    private static string KeptOf(Setup setup, string hash) => Path.Combine(ShardOf(setup, hash), $"{hash}-small.webp");

    private static string MarkerOf(Setup setup, string hash) => Path.Combine(ShardOf(setup, hash), $"{hash}-small.failed");

    private static async Task<byte[]> ReadAsync(Stream? stream, CancellationToken ct)
    {
        Assert.NotNull(stream);
        await using (stream)
        {
            using MemoryStream copy = new();
            await stream.CopyToAsync(copy, ct);
            return copy.ToArray();
        }
    }

    private static SKBitmap Decode(byte[] webp)
    {
        using SKCodec codec = SKCodec.Create(new MemoryStream(webp))!;
        Assert.Equal(SKEncodedImageFormat.Webp, codec.EncodedFormat);
        return SKBitmap.Decode(webp);
    }

    [Fact]
    public async Task A_small_thumbnail_fits_the_longer_edge_in_320_pixels_as_webp()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Setup setup = NewSetup();

        string jpeg = await StoreAsync(setup, TestImages.Image(1200, 800, SKEncodedImageFormat.Jpeg), ct);
        using SKBitmap landscape = Decode(await ReadAsync(await setup.Service.OpenSmallAsync(jpeg, "image/jpeg", ct), ct));
        Assert.Equal((320, 213), (landscape.Width, landscape.Height));

        string png = await StoreAsync(setup, TestImages.Image(800, 1200, SKEncodedImageFormat.Png), ct);
        using SKBitmap portrait = Decode(await ReadAsync(await setup.Service.OpenSmallAsync(png, "image/png", ct), ct));
        Assert.Equal((213, 320), (portrait.Width, portrait.Height));

        string webp = await StoreAsync(setup, TestImages.Image(100, 80, SKEncodedImageFormat.Webp), ct);
        using SKBitmap tiny = Decode(await ReadAsync(await setup.Service.OpenSmallAsync(webp, "image/webp", ct), ct));
        Assert.Equal((100, 80), (tiny.Width, tiny.Height));
    }

    [Fact]
    public void A_jpeg_is_decoded_no_smaller_than_its_thumbnail_so_it_is_only_ever_shrunk()
    {
        // Shrinking while decoding goes in eighths: 1200 wide decodes at 300 for a quarter and 450 for three eighths.
        using SKCodec landscape = SKCodec.Create(new MemoryStream(TestImages.Image(1200, 800, SKEncodedImageFormat.Jpeg)))!;
        Assert.Equal(new SKSizeI(450, 300), ThumbnailService.DecodeSize(landscape, 320, 213));

        using SKCodec scan = SKCodec.Create(new MemoryStream(TestImages.Image(2000, 1333, SKEncodedImageFormat.Jpeg)))!;
        SKSizeI decoded = ThumbnailService.DecodeSize(scan, 320, 213);
        Assert.Equal(new SKSizeI(500, 334), decoded);

        using SKCodec small = SKCodec.Create(new MemoryStream(TestImages.Image(100, 80, SKEncodedImageFormat.Jpeg)))!;
        Assert.Equal(new SKSizeI(100, 80), ThumbnailService.DecodeSize(small, 100, 80));
    }

    [Fact]
    public async Task A_thumbnail_is_turned_upright_by_its_exif_orientation()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Setup setup = NewSetup();
        byte[] jpeg = TestImages.WithExifOrientation(TestImages.Image(1200, 800, SKEncodedImageFormat.Jpeg), 6);
        string hash = await StoreAsync(setup, jpeg, ct);

        using SKBitmap thumbnail = Decode(await ReadAsync(await setup.Service.OpenSmallAsync(hash, "image/jpeg", ct), ct));

        Assert.Equal((213, 320), (thumbnail.Width, thumbnail.Height));
        SKColor topRight = thumbnail.GetPixel(thumbnail.Width - 4, 4);
        SKColor topLeft = thumbnail.GetPixel(4, 4);
        Assert.True(topRight.Red > 200 && topRight.Green < 80 && topRight.Blue < 80, $"top-right was {topRight}");
        Assert.True(topLeft.Red > 200 && topLeft.Green > 200 && topLeft.Blue > 200, $"top-left was {topLeft}");
    }

    [Fact]
    public async Task A_kept_thumbnail_is_served_without_decoding_the_original_again()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Setup setup = NewSetup();
        string hash = await StoreAsync(setup, TestImages.Image(1200, 800, SKEncodedImageFormat.Jpeg), ct);
        await ReadAsync(await setup.Service.OpenSmallAsync(hash, "image/jpeg", ct), ct);

        byte[] other = TestImages.Image(50, 50, SKEncodedImageFormat.Webp);
        await File.WriteAllBytesAsync(KeptOf(setup, hash), other, ct);
        Assert.Equal(other, await ReadAsync(await setup.Service.OpenSmallAsync(hash, "image/jpeg", ct), ct));

        Directory.Delete(setup.Folders.CachePath, recursive: true);
        using SKBitmap again = Decode(await ReadAsync(await setup.Service.OpenSmallAsync(hash, "image/jpeg", ct), ct));
        Assert.Equal(320, again.Width);
    }

    [Fact]
    public async Task An_image_over_the_pixel_limit_or_one_that_cannot_be_decoded_gets_no_thumbnail_and_a_failed_marker()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        byte[] big = TestImages.Image(1200, 800, SKEncodedImageFormat.Jpeg);

        Setup limited = NewSetup(900_000);
        string bigHash = await StoreAsync(limited, big, ct);
        Assert.Null(await limited.Service.OpenSmallAsync(bigHash, "image/jpeg", ct));
        Assert.True(File.Exists(MarkerOf(limited, bigHash)));

        Setup roomy = NewSetup(1_000_000);
        string roomyHash = await StoreAsync(roomy, big, ct);
        await using (Stream? kept = await roomy.Service.OpenSmallAsync(roomyHash, "image/jpeg", ct))
        {
            Assert.NotNull(kept);
        }

        Setup setup = NewSetup();
        string headerOnly = await StoreAsync(setup, TestImages.Jpeg(100, 100), ct);
        Assert.Null(await setup.Service.OpenSmallAsync(headerOnly, "image/jpeg", ct));
        Assert.True(File.Exists(MarkerOf(setup, headerOnly)));

        string pdf = await StoreAsync(setup, "%PDF-1.4 not an image"u8.ToArray(), ct);
        Assert.Null(await setup.Service.OpenSmallAsync(pdf, "application/pdf", ct));
        Assert.False(File.Exists(MarkerOf(setup, pdf)));

        string marked = await StoreAsync(setup, big, ct);
        Directory.CreateDirectory(ShardOf(setup, marked));
        await File.WriteAllBytesAsync(MarkerOf(setup, marked), [], ct);
        Assert.Null(await setup.Service.OpenSmallAsync(marked, "image/jpeg", ct));
        Assert.False(File.Exists(KeptOf(setup, marked)));

        string truncated = await StoreAsync(setup, big[..(big.Length / 2)], ct);
        Assert.Null(await setup.Service.OpenSmallAsync(truncated, "image/jpeg", ct));
        Assert.True(File.Exists(MarkerOf(setup, truncated)));
    }

    [Fact]
    public async Task A_missing_original_is_refused_without_a_failed_marker()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Setup setup = NewSetup();
        byte[] bytes = TestImages.Image(1200, 800, SKEncodedImageFormat.Jpeg);
        string hash = Hash(bytes);

        WriteRejectedException refusal = await Assert.ThrowsAsync<WriteRejectedException>(() => setup.Service.OpenSmallAsync(hash, "image/jpeg", ct));

        Assert.Equal("media_missing", refusal.Code);
        Assert.False(File.Exists(MarkerOf(setup, hash)));

        await setup.Storage.SaveAsync(hash, bytes, ct);
        await using Stream? thumbnail = await setup.Service.OpenSmallAsync(hash, "image/jpeg", ct);
        Assert.NotNull(thumbnail);
    }

    [Fact]
    public async Task Concurrent_requests_for_one_thumbnail_get_the_same_bytes_and_leave_no_temporary_file()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Setup setup = NewSetup();
        string hash = await StoreAsync(setup, TestImages.Image(1200, 800, SKEncodedImageFormat.Jpeg), ct);

        byte[][] results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(async () =>
            await ReadAsync(await setup.Service.OpenSmallAsync(hash, "image/jpeg", ct), ct), ct)));

        Assert.All(results, r => Assert.Equal(results[0], r));
        Assert.Single(Directory.GetFiles(ShardOf(setup, hash)));
    }
}
