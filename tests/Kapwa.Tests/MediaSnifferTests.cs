using Kapwa.Core.Media;

using Xunit;

namespace Kapwa.Tests;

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
}
