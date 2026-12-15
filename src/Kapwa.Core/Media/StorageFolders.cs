using Microsoft.Extensions.Logging;

namespace Kapwa.Core.Media;

// Where Kapwa keeps its files: the media folder holds the stored files and the cache folder what can be made again.
public sealed class StorageFolders
{
    // The settings that place the folders: the root holds both unless one is moved.
    public const string PathSetting = "Storage:Path";
    public const string MediaPathSetting = "Storage:MediaPath";
    public const string CachePathSetting = "Storage:CachePath";

    private StorageFolders(string mediaPath, string mediaSetting, string cachePath, string cacheSetting)
    {
        MediaPath = mediaPath;
        MediaSetting = mediaSetting;
        CachePath = cachePath;
        CacheSetting = cacheSetting;
    }

    public string MediaPath { get; }

    // The setting that placed the media folder.
    public string MediaSetting { get; }

    public string CachePath { get; }

    // The setting that placed the cache folder.
    public string CacheSetting { get; }

    public static StorageFolders Resolve(string root, string? mediaPath, string? cachePath)
    {
        bool mediaSet = !string.IsNullOrWhiteSpace(mediaPath);
        bool cacheSet = !string.IsNullOrWhiteSpace(cachePath);
        string media = FullFolderPath(mediaSet ? mediaPath! : Path.Combine(root, "media"));
        string cache = FullFolderPath(cacheSet ? cachePath! : Path.Combine(root, "cache"));
        string mediaSetting = mediaSet ? MediaPathSetting : PathSetting;
        string cacheSetting = cacheSet ? CachePathSetting : PathSetting;

        if (Overlap(media, cache))
        {
            throw new InvalidOperationException(
                $"The media folder '{media}' ({mediaSetting}) and the cache folder '{cache}' ({cacheSetting}) overlap: neither may be or lie inside the other.");
        }

        return new StorageFolders(media, mediaSetting, cache, cacheSetting);
    }

    // Creates each folder, proves it can be written, and logs where it is; a folder that cannot be written stops the start.
    public void Prepare(ILogger logger)
    {
        Prepare(logger, "Media", "media", MediaPath, MediaSetting);
        Prepare(logger, "Cache", "cache", CachePath, CacheSetting);
    }

    private static void Prepare(ILogger logger, string title, string name, string path, string setting)
    {
        try
        {
            Directory.CreateDirectory(path);
            string probe = Path.Combine(path, $".write-test-{Guid.NewGuid():N}");
            File.WriteAllBytes(probe, [0]);
            File.Delete(probe);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException($"Kapwa cannot write to the {name} folder '{path}' ({setting}): {e.Message}", e);
        }

        logger.LogInformation("{Title} folder: {Path} ({Setting})", title, path, setting);
    }

    // A folder's full path without a trailing separator, so a folder configured with one still prefixes its files
    // and compares equal to the same folder configured without.
    public static string FullFolderPath(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    // Ordinal, with a separator boundary, so '/data/media2' does not lie inside '/data/media'.
    private static bool Overlap(string a, string b) =>
        string.Equals(a, b, StringComparison.Ordinal) || Inside(a, b) || Inside(b, a);

    private static bool Inside(string folder, string parent) =>
        folder.StartsWith(parent + Path.DirectorySeparatorChar, StringComparison.Ordinal);
}
