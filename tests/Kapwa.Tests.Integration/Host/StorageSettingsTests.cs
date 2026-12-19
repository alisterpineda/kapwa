using System.Runtime.Versioning;
using System.Security.Cryptography;

using Kapwa.Core.Media;
using Kapwa.Core.Model;

using Xunit;

namespace Kapwa.Tests.Integration.Host;

public class StorageSettingsTests(PostgresFixture postgres)
{
    private static readonly string Sep = Path.DirectorySeparatorChar.ToString();

    [Fact]
    public void The_media_and_cache_folders_default_under_the_root_and_move_with_their_own_settings()
    {
        string root = Path.GetFullPath(Sep + "r");

        StorageFolders defaults = StorageFolders.Resolve(root, null, null);
        Assert.Equal(Path.Combine(root, "media"), defaults.MediaPath);
        Assert.Equal(Path.Combine(root, "cache"), defaults.CachePath);
        Assert.Equal("Storage:Path", defaults.MediaSetting);
        Assert.Equal("Storage:Path", defaults.CacheSetting);

        string media = Path.GetFullPath(Sep + "m");
        string cache = Path.GetFullPath(Sep + "c");
        StorageFolders moved = StorageFolders.Resolve(root, media, cache);
        Assert.Equal(media, moved.MediaPath);
        Assert.Equal(cache, moved.CachePath);
        Assert.Equal("Storage:MediaPath", moved.MediaSetting);
        Assert.Equal("Storage:CachePath", moved.CacheSetting);

        StorageFolders blank = StorageFolders.Resolve(root, "", "   ");
        Assert.Equal(defaults.MediaPath, blank.MediaPath);
        Assert.Equal(defaults.CachePath, blank.CachePath);
        Assert.Equal("Storage:Path", blank.MediaSetting);
        Assert.Equal("Storage:Path", blank.CacheSetting);
    }

    [Fact]
    public void Overlapping_media_and_cache_folders_are_refused_naming_their_settings()
    {
        string root = Path.GetFullPath(Sep + "r");
        string media = Path.Combine(root, "media");

        InvalidOperationException inside = Assert.Throws<InvalidOperationException>(
            () => StorageFolders.Resolve(root, null, Path.Combine(media, "cache")));
        Assert.Contains(media, inside.Message);
        Assert.Contains(Path.Combine(media, "cache"), inside.Message);
        Assert.Contains("Storage:Path", inside.Message);
        Assert.Contains("Storage:CachePath", inside.Message);

        InvalidOperationException same = Assert.Throws<InvalidOperationException>(
            () => StorageFolders.Resolve(root, null, media));
        Assert.Contains("Storage:CachePath", same.Message);
        Assert.Contains("Storage:Path", same.Message);

        string cache = Path.Combine(root, "cache");
        InvalidOperationException contains = Assert.Throws<InvalidOperationException>(
            () => StorageFolders.Resolve(root, Path.Combine(cache, "m"), null));
        Assert.Contains("Storage:MediaPath", contains.Message);
        Assert.Contains(Path.Combine(cache, "m"), contains.Message);
        Assert.Contains(cache, contains.Message);

        // A shared name prefix is not containment.
        StorageFolders sibling = StorageFolders.Resolve(root, null, media + "2");
        Assert.Equal(media + "2", sibling.CachePath);
    }

    [Fact]
    public async Task An_upload_lands_in_the_media_folder_under_the_storage_root()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User owner) = await TestTokens.MintAsync(factory);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, owner.Id);
        (Guid sourceId, Guid[] holdings) = await Rest.MediaTests.CreateSourceAsync(web, ["Archive A"], ct);

        byte[] png = TestImages.Png();
        await TestMedia.UploadToSourceAsync(web, sourceId, holdings[0], png, "a.png", ct);

        string sha = Convert.ToHexStringLower(SHA256.HashData(png));
        Assert.Equal(Path.Combine(factory.StoragePath, "media"), factory.MediaPath);
        string[] stored = Directory.GetFiles(Path.Combine(factory.StoragePath, "media"), sha, SearchOption.AllDirectories);
        Assert.Single(stored);
        Assert.Equal(png, await File.ReadAllBytesAsync(stored[0], ct));
    }

    [Fact]
    public async Task The_api_refuses_to_start_without_a_storage_path()
    {
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString)
        {
            Settings = new Dictionary<string, string?> { ["Storage:Path"] = null },
        };

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => factory.CreateClient());
        Assert.Equal("Missing configuration value 'Storage:Path'.", error.Message);
    }

    [Fact]
    public async Task Startup_creates_and_logs_both_storage_folders()
    {
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        CapturingLoggerProvider logs = new();
        await using KapwaApiFactory factory = new(connectionString) { LoggerProvider = logs };

        using HttpClient client = factory.CreateClient();

        Assert.True(Directory.Exists(factory.MediaPath));
        Assert.True(Directory.Exists(factory.CachePath));
        Assert.Contains(logs.Entries, e => e.Category == "Kapwa.Storage" && e.Message.Contains(factory.MediaPath));
        Assert.Contains(logs.Entries, e => e.Category == "Kapwa.Storage" && e.Message.Contains(factory.CachePath));
        Assert.Empty(Directory.GetFiles(factory.MediaPath));
        Assert.Empty(Directory.GetFiles(factory.CachePath));
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task Startup_refuses_a_storage_folder_it_cannot_write()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "File modes do not refuse writes on Windows.");
        Assert.SkipWhen(Environment.UserName == "root" || Environment.IsPrivilegedProcess, "A root user writes where a mode refuses.");

        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        string locked = Path.Combine(TestPaths.NewStoragePath(), "locked-cache");
        Directory.CreateDirectory(locked);
        UnixFileMode open = File.GetUnixFileMode(locked);
        File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        try
        {
            await using KapwaApiFactory factory = new(connectionString)
            {
                Settings = new Dictionary<string, string?> { ["Storage:CachePath"] = locked },
            };

            InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => factory.CreateClient());
            Assert.Contains(locked, error.Message);
            Assert.Contains("Storage:CachePath", error.Message);
        }
        finally
        {
            File.SetUnixFileMode(locked, open);
        }
    }
}
