namespace Kapwa.Tests.Core;

public static class TestPaths
{
    // A storage root no other test host shares.
    public static string NewStoragePath() =>
        Path.Combine(Path.GetTempPath(), "kapwa-storage-" + Guid.NewGuid().ToString("N"));

    // A media directory no other test host shares.
    public static string NewMediaPath() =>
        Path.Combine(Path.GetTempPath(), "kapwa-media-" + Guid.NewGuid().ToString("N"));
}
