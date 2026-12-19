using Kapwa.Core.Media;

using Xunit;

namespace Kapwa.Tests.Unit;

public class MediaSnifferTests
{
    [Fact]
    public void Any_file_type_is_named_from_its_bytes()
    {
        byte[] png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0];
        byte[] jpeg = [0xFF, 0xD8, 0xFF, 0xE0];
        byte[] webp = "RIFF\0\0\0\0WEBPVP8 "u8.ToArray();

        Assert.Equal("image/png", MediaSniffer.DetectAny(png));
        Assert.Equal("image/jpeg", MediaSniffer.DetectAny(jpeg));
        Assert.Equal("image/webp", MediaSniffer.DetectAny(webp));
        Assert.Equal("application/pdf", MediaSniffer.DetectAny("%PDF-1.7"u8));
        Assert.Equal("image/tiff", MediaSniffer.DetectAny("II*\0"u8));
        Assert.Equal("image/tiff", MediaSniffer.DetectAny("MM\0*"u8));
        Assert.Equal("application/zip", MediaSniffer.DetectAny("PK\u0003\u0004"u8));
        Assert.Equal("application/octet-stream", MediaSniffer.DetectAny("hello"u8));

        Assert.True(MediaSniffer.IsImage("image/jpeg"));
        Assert.True(MediaSniffer.IsImage("image/png"));
        Assert.True(MediaSniffer.IsImage("image/webp"));
        Assert.False(MediaSniffer.IsImage("application/pdf"));
        Assert.False(MediaSniffer.IsImage("image/tiff"));
        Assert.False(MediaSniffer.IsImage("application/zip"));
        Assert.False(MediaSniffer.IsImage("application/octet-stream"));
    }

    [Fact]
    public void A_jpeg_s_size_is_read_from_its_frame_header_after_other_segments()
    {
        const int Soi = 2;
        const int Sof = 20; // after SOI and the 18-byte APP0 segment

        byte[] plain = TestImages.Jpeg(1024, 768);
        Assert.Equal((1024, 768), MediaSniffer.JpegSize(plain));

        // A DHT segment whose bytes would read as 4 by 2 if mistaken for a frame header.
        byte[] dht = [0xFF, 0xC4, 0x00, 0x0B, 0x00, 0x08, 0x00, 0x02, 0x00, 0x04, 0x03, 0x01, 0x00];
        byte[] withDht = [.. plain[..Sof], .. dht, .. plain[Sof..]];
        Assert.Equal((1024, 768), MediaSniffer.JpegSize(withDht));

        byte[] progressive = TestImages.Jpeg(300, 300);
        progressive[Sof + 1] = 0xC2;
        Assert.Equal((300, 300), MediaSniffer.JpegSize(progressive));

        Assert.Null(MediaSniffer.JpegSize(TestImages.Png()));
        Assert.Null(MediaSniffer.JpegSize(plain[..(Sof + 6)]));
        Assert.Null(MediaSniffer.JpegSize(TestImages.Jpeg(512, 0)));
        Assert.Null(MediaSniffer.JpegSize(TestImages.Jpeg(0, 512)));
        Assert.Null(MediaSniffer.JpegSize(plain[..Soi]));

        // Start of scan before any frame header.
        byte[] scanFirst = [0xFF, 0xD8, 0xFF, 0xDA, 0x00, 0x02, 0xFF, 0xC0, 0x00, 0x11, 0x08, 0x00, 0x10, 0x00, 0x10, 0x03];
        Assert.Null(MediaSniffer.JpegSize(scanFirst));
    }
}
