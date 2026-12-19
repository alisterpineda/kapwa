using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;

using Kapwa.Core;
using Kapwa.Core.Media;
using Kapwa.Core.Model;
using Kapwa.Core.Reads;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using ModelContextProtocol.Client;

using Xunit;

namespace Kapwa.Tests.Integration.Rest;

public class PersonPhotoTests(PostgresFixture postgres)
{
    [Fact]
    public async Task A_person_reads_no_photo_and_then_the_photo_set_with_its_original_reported_removed_once_it_is_gone()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User user) = await TestTokens.MintAsync(factory);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);
        Guid personId = await WebTestClient.CreateAsync(web, "/api/persons", new { nameAsWritten = "Ana Reyes" }, ct);
        Guid sourceId = await WebTestClient.CreateAsync(web, "/api/sources", new { title = "Photo of Ana Reyes" }, ct);
        Guid fileId = await TestMedia.UploadToSourceAsync(web, sourceId, null, TestImages.Jpeg(2000, 1500), "ana.jpg", ct);

        JsonElement before = await WebTestClient.GetOkAsync(web, $"/api/persons/{personId}", ct);
        Assert.Equal(JsonValueKind.Null, before.GetProperty("photo").ValueKind);

        string key = new('a', 64);
        await using (AsyncServiceScope scope = factory.Services.CreateAsyncScope())
        {
            Actor actor = await TestActors.ForUserAsync(scope.ServiceProvider, user.UserName!, ct);
            await TestWrites.RunAsync(
                scope.ServiceProvider,
                actor,
                (writes, token) => writes.SetPersonPhotoAsync(personId, key, fileId, null, new PhotoFrameView(0.1, 0.2, 0.375, 0.5), token),
                ct);
        }

        JsonElement set = await WebTestClient.GetOkAsync(web, $"/api/persons/{personId}", ct);
        JsonElement photo = set.GetProperty("photo");
        Assert.Equal(key, photo.GetProperty("key").GetString());
        Assert.Equal(fileId, photo.GetProperty("fromMediaId").GetGuid());
        Assert.Equal(JsonValueKind.Null, photo.GetProperty("fromCitationImageId").ValueKind);
        Assert.False(photo.GetProperty("originalRemoved").GetBoolean());
        JsonElement frame = photo.GetProperty("frame");
        Assert.Equal([0.1, 0.2, 0.375, 0.5], [frame.GetProperty("left").GetDouble(), frame.GetProperty("top").GetDouble(), frame.GetProperty("width").GetDouble(), frame.GetProperty("height").GetDouble()]);
        int version = set.GetProperty("version").GetInt32();

        HttpResponseMessage removed = await WebTestClient.SendJsonAsync(web, HttpMethod.Delete, $"/api/media/{fileId}", null, ct);
        Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);

        JsonElement after = await WebTestClient.GetOkAsync(web, $"/api/persons/{personId}", ct);
        JsonElement keptPhoto = after.GetProperty("photo");
        Assert.Equal(key, keptPhoto.GetProperty("key").GetString());
        Assert.Equal(fileId, keptPhoto.GetProperty("fromMediaId").GetGuid());
        Assert.True(keptPhoto.GetProperty("originalRemoved").GetBoolean());
        Assert.Equal(version, after.GetProperty("version").GetInt32());
    }

    [Fact]
    public async Task A_photo_taken_from_a_file_or_an_image_is_saved_cleared_and_refused_unless_it_is_a_small_square_jpeg_from_one_live_original()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);
        Guid personId = await WebTestClient.CreateAsync(web, "/api/persons", new { nameAsWritten = "Ana Reyes" }, ct);
        Guid sourceId = await WebTestClient.CreateAsync(web, "/api/sources", new { title = "Photo of Ana Reyes" }, ct);
        Guid fileId = await TestMedia.UploadToSourceAsync(web, sourceId, null, TestImages.Jpeg(2000, 1500), "ana.jpg", ct);
        Guid goneId = await TestMedia.UploadToSourceAsync(web, sourceId, null, TestImages.Jpeg(1000, 900), "gone.jpg", ct);
        Guid pdfId = await TestMedia.UploadToSourceAsync(web, sourceId, null, "%PDF-1.7\n"u8.ToArray(), "letter.pdf", ct);
        Guid hugeId = await TestMedia.UploadToSourceAsync(web, sourceId, null, TestImages.Jpeg(800, 800), "huge.jpg", ct);
        await using (AsyncServiceScope scope = factory.Services.CreateAsyncScope())
        {
            // Stands in for a file past the cap on originals, which is too large to upload in a test.
            await scope.ServiceProvider.GetRequiredService<KapwaDbContext>().Media
                .Where(m => m.Id == hugeId)
                .ExecuteUpdateAsync(m => m.SetProperty(x => x.ByteSize, MediaLimits.PhotoOriginalBytes + 1), ct);
        }

        Guid citationId = await TestMedia.LoadCitationAsync(client, ct);
        Guid imageId = await TestMedia.UploadToCitationAsync(web, citationId, TestImages.Png(), ct);
        Assert.Equal(HttpStatusCode.NoContent, (await WebTestClient.SendJsonAsync(web, HttpMethod.Delete, $"/api/media/{goneId}", null, ct)).StatusCode);

        async Task<HashSet<Guid>> AuditIdsAsync()
        {
            await using AsyncServiceScope scope = factory.Services.CreateAsyncScope();
            KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
            return (await db.AuditEntries.Select(a => a.Id).ToListAsync(ct)).ToHashSet();
        }

        async Task<List<AuditEntry>> NewAuditRowsAsync(HashSet<Guid> known)
        {
            await using AsyncServiceScope scope = factory.Services.CreateAsyncScope();
            KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
            return (await db.AuditEntries.AsNoTracking().ToListAsync(ct)).Where(a => !known.Contains(a.Id)).ToList();
        }

        async Task<string> PhotoJsonAsync() =>
            (await WebTestClient.GetOkAsync(web, $"/api/persons/{personId}", ct)).GetProperty("photo").GetRawText();

        async Task AssertRefusedAsync(HttpResponseMessage response, HttpStatusCode status, string code, string before)
        {
            Assert.Equal(status, response.StatusCode);
            Assert.Equal(code, (await response.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
            Assert.Equal(before, await PhotoJsonAsync());
        }

        (double, double, double, double) frame = (0.1, 0.2, 0.375, 0.5);
        byte[] photo = TestImages.Jpeg(512, 512);
        string key = Convert.ToHexStringLower(SHA256.HashData(photo));

        HashSet<Guid> known = await AuditIdsAsync();
        HttpResponseMessage saved = await TestMedia.PhotoFormAsync(web, personId, photo, fileId, null, frame, ct);
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        JsonElement answer = await saved.Content.ReadFromJsonAsync<JsonElement>(ct);
        Assert.Equal(key, answer.GetProperty("key").GetString());
        Assert.Equal(sourceId, answer.GetProperty("sourceId").GetGuid());
        List<AuditEntry> written = await NewAuditRowsAsync(known);
        Assert.NotEmpty(written);
        Assert.Single(written.Select(a => a.BatchId).Distinct());

        JsonElement person = await WebTestClient.GetOkAsync(web, $"/api/persons/{personId}", ct);
        JsonElement read = person.GetProperty("photo");
        Assert.Equal(key, read.GetProperty("key").GetString());
        Assert.Equal(fileId, read.GetProperty("fromMediaId").GetGuid());
        Assert.Equal(JsonValueKind.Null, read.GetProperty("fromCitationImageId").ValueKind);
        JsonElement readFrame = read.GetProperty("frame");
        Assert.Equal([0.1, 0.2, 0.375, 0.5], [readFrame.GetProperty("left").GetDouble(), readFrame.GetProperty("top").GetDouble(), readFrame.GetProperty("width").GetDouble(), readFrame.GetProperty("height").GetDouble()]);
        string saved1 = read.GetRawText();

        await AssertRefusedAsync(await TestMedia.PhotoFormAsync(web, personId, TestImages.Jpeg(600, 599), fileId, null, frame, ct), HttpStatusCode.BadRequest, "invalid_media", saved1);
        await AssertRefusedAsync(await TestMedia.PhotoFormAsync(web, personId, TestImages.Jpeg(1025, 1025), fileId, null, frame, ct), HttpStatusCode.BadRequest, "invalid_media", saved1);
        await AssertRefusedAsync(await TestMedia.PhotoFormAsync(web, personId, TestImages.Png(), fileId, null, frame, ct), HttpStatusCode.BadRequest, "invalid_media", saved1);
        await AssertRefusedAsync(await TestMedia.PhotoFormAsync(web, personId, TestImages.Jpeg(512, 512, 2 * 1024 * 1024), fileId, null, frame, ct), HttpStatusCode.BadRequest, "media_too_large", saved1);
        await AssertRefusedAsync(await TestMedia.PhotoFormAsync(web, personId, photo, fileId, imageId, frame, ct), HttpStatusCode.BadRequest, "invalid_value", saved1);
        await AssertRefusedAsync(await TestMedia.PhotoFormAsync(web, personId, photo, null, null, frame, ct), HttpStatusCode.BadRequest, "invalid_value", saved1);
        await AssertRefusedAsync(await TestMedia.PhotoFormAsync(web, personId, photo, fileId, null, (0.6, 0.2, 0.5, 0.5), ct), HttpStatusCode.BadRequest, "invalid_value", saved1);
        await AssertRefusedAsync(await TestMedia.PhotoFormAsync(web, personId, photo, goneId, null, frame, ct), HttpStatusCode.NotFound, "record_not_found", saved1);
        await AssertRefusedAsync(await TestMedia.PhotoFormAsync(web, personId, photo, Guid.NewGuid(), null, frame, ct), HttpStatusCode.NotFound, "record_not_found", saved1);
        await AssertRefusedAsync(await TestMedia.PhotoFormAsync(web, personId, photo, pdfId, null, frame, ct), HttpStatusCode.BadRequest, "invalid_media", saved1);
        await AssertRefusedAsync(await TestMedia.PhotoFormAsync(web, personId, photo, hugeId, null, frame, ct), HttpStatusCode.BadRequest, "invalid_media", saved1);

        byte[] second = TestImages.Jpeg(256, 256);
        HttpResponseMessage replaced = await TestMedia.PhotoFormAsync(web, personId, second, null, imageId, (0, 0, 1, 1), ct);
        Assert.Equal(HttpStatusCode.OK, replaced.StatusCode);
        JsonElement replacedAnswer = await replaced.Content.ReadFromJsonAsync<JsonElement>(ct);
        Assert.Equal(JsonValueKind.Null, replacedAnswer.GetProperty("sourceId").ValueKind);
        JsonElement replacedPhoto = (await WebTestClient.GetOkAsync(web, $"/api/persons/{personId}", ct)).GetProperty("photo");
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(second)), replacedPhoto.GetProperty("key").GetString());
        Assert.Equal(JsonValueKind.Null, replacedPhoto.GetProperty("fromMediaId").ValueKind);
        Assert.Equal(imageId, replacedPhoto.GetProperty("fromCitationImageId").GetGuid());

        HttpResponseMessage cleared = await WebTestClient.SendJsonAsync(web, HttpMethod.Delete, $"/api/persons/{personId}/photo", null, ct);
        Assert.Equal(HttpStatusCode.NoContent, cleared.StatusCode);
        Assert.Equal(JsonValueKind.Null, (await WebTestClient.GetOkAsync(web, $"/api/persons/{personId}", ct)).GetProperty("photo").ValueKind);

        known = await AuditIdsAsync();
        HttpResponseMessage clearedAgain = await WebTestClient.SendJsonAsync(web, HttpMethod.Delete, $"/api/persons/{personId}/photo", null, ct);
        Assert.Equal(HttpStatusCode.NoContent, clearedAgain.StatusCode);
        Assert.Empty(await NewAuditRowsAsync(known));

        Guid unknown = Guid.NewGuid();
        HttpResponseMessage noPersonSave = await TestMedia.PhotoFormAsync(web, unknown, photo, fileId, null, frame, ct);
        Assert.Equal(HttpStatusCode.NotFound, noPersonSave.StatusCode);
        Assert.Equal("person_not_found", (await noPersonSave.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
        HttpResponseMessage noPersonClear = await WebTestClient.SendJsonAsync(web, HttpMethod.Delete, $"/api/persons/{unknown}/photo", null, ct);
        Assert.Equal(HttpStatusCode.NotFound, noPersonClear.StatusCode);
        Assert.Equal("person_not_found", (await noPersonClear.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task A_photo_uploaded_with_its_original_files_the_original_on_a_new_or_existing_source_in_one_batch()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User user) = await TestTokens.MintAsync(factory);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);
        Guid personId = await WebTestClient.CreateAsync(web, "/api/persons", new { nameAsWritten = "Ana Reyes" }, ct);
        (double, double, double, double) frame = (0.1, 0.2, 0.375, 0.5);
        byte[] photo = TestImages.Jpeg(512, 512);
        byte[] original = TestImages.Jpeg(2000, 1500);

        async Task<List<AuditEntry>> AuditAsync()
        {
            await using AsyncServiceScope scope = factory.Services.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<KapwaDbContext>().AuditEntries.AsNoTracking().ToListAsync(ct);
        }

        async Task<int> CountAsync<T>() where T : class
        {
            await using AsyncServiceScope scope = factory.Services.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<KapwaDbContext>().Set<T>().CountAsync(ct);
        }

        async Task<Guid> PhotoFileAsync() =>
            (await WebTestClient.GetOkAsync(web, $"/api/persons/{personId}", ct)).GetProperty("photo").GetProperty("fromMediaId").GetGuid();

        // A new source from the title.
        HashSet<Guid> known = (await AuditAsync()).Select(a => a.Id).ToHashSet();
        HttpResponseMessage first = await TestMedia.PhotoFormAsync(web, personId, photo, null, null, frame, ct, original, "ana-original.jpg", null, "Photo of Ana Reyes");
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Guid newSourceId = (await first.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("sourceId").GetGuid();
        Guid fileId = await PhotoFileAsync();
        List<AuditEntry> written = (await AuditAsync()).Where(a => !known.Contains(a.Id)).ToList();
        Assert.Single(written.Select(a => a.BatchId).Distinct());
        JsonElement page = await WebTestClient.GetOkAsync(web, $"/api/sources/{newSourceId}", ct);
        Assert.Equal("Photo of Ana Reyes", page.GetProperty("untrusted").GetProperty("title").GetString());
        JsonElement file = Assert.Single(page.GetProperty("files").EnumerateArray());
        Assert.Equal(fileId, file.GetProperty("mediaId").GetGuid());
        Assert.Equal("ana-original.jpg", file.GetProperty("untrusted").GetProperty("originalFileName").GetString());
        Assert.Empty(file.GetProperty("holdingIds").EnumerateArray());
        Assert.Empty(page.GetProperty("holdings").EnumerateArray());

        // The same bytes on that source: no new file.
        int files = await CountAsync<MediaItem>();
        HttpResponseMessage again = await TestMedia.PhotoFormAsync(web, personId, TestImages.Jpeg(256, 256), null, null, frame, ct, original, "again.jpg", newSourceId);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Equal(newSourceId, (await again.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("sourceId").GetGuid());
        Assert.Equal(fileId, await PhotoFileAsync());
        Assert.Equal(files, await CountAsync<MediaItem>());

        // New bytes on another source.
        Guid otherSourceId = await WebTestClient.CreateAsync(web, "/api/sources", new { title = "Album" }, ct);
        known = (await AuditAsync()).Select(a => a.Id).ToHashSet();
        HttpResponseMessage other = await TestMedia.PhotoFormAsync(web, personId, photo, null, null, frame, ct, TestImages.Jpeg(3000, 2000), "other.jpg", otherSourceId);
        Assert.Equal(HttpStatusCode.OK, other.StatusCode);
        Guid otherFileId = await PhotoFileAsync();
        Assert.NotEqual(fileId, otherFileId);
        Assert.Single((await AuditAsync()).Where(a => !known.Contains(a.Id)).Select(a => a.BatchId).Distinct());
        JsonElement otherFile = Assert.Single((await WebTestClient.GetOkAsync(web, $"/api/sources/{otherSourceId}", ct)).GetProperty("files").EnumerateArray());
        Assert.Equal(otherFileId, otherFile.GetProperty("mediaId").GetGuid());
        Assert.Empty(otherFile.GetProperty("holdingIds").EnumerateArray());

        // Refusals write nothing.
        known = (await AuditAsync()).Select(a => a.Id).ToHashSet();
        int sources = await CountAsync<Source>();
        files = await CountAsync<MediaItem>();
        byte[] tiffBytes = [(byte)'I', (byte)'I', 42, 0, 8, 0, 0, 0];
        HttpResponseMessage tiff = await TestMedia.PhotoFormAsync(web, personId, photo, null, null, frame, ct, tiffBytes, "scan.tif", null, "Scan");
        Assert.Equal(HttpStatusCode.BadRequest, tiff.StatusCode);
        Assert.Equal("invalid_media", (await tiff.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
        Assert.Null(await factory.Services.GetRequiredService<IMediaStorage>().ReadAsync(Convert.ToHexStringLower(SHA256.HashData(tiffBytes)), ct));
        HttpResponseMessage big = await TestMedia.PhotoFormAsync(web, personId, TestImages.Jpeg(1025, 1025), null, null, frame, ct, original, "o.jpg", null, "Too big");
        Assert.Equal(HttpStatusCode.BadRequest, big.StatusCode);
        Assert.Equal("invalid_media", (await big.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
        HttpResponseMessage neither = await TestMedia.PhotoFormAsync(web, personId, photo, null, null, frame, ct, original, "o.jpg");
        Assert.Equal("invalid_value", (await neither.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
        HttpResponseMessage both = await TestMedia.PhotoFormAsync(web, personId, photo, null, null, frame, ct, original, "o.jpg", otherSourceId, "Both");
        Assert.Equal("invalid_value", (await both.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
        HttpResponseMessage noSource = await TestMedia.PhotoFormAsync(web, personId, photo, null, null, frame, ct, original, "o.jpg", Guid.NewGuid());
        Assert.Equal(HttpStatusCode.NotFound, noSource.StatusCode);
        Assert.Equal("record_not_found", (await noSource.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
        Assert.Equal(known.Count, (await AuditAsync()).Count);
        Assert.Equal(sources, await CountAsync<Source>());
        Assert.Equal(files, await CountAsync<MediaItem>());
        Assert.Equal(otherFileId, await PhotoFileAsync());
    }

    [Fact]
    public async Task The_current_photo_is_served_by_its_key_and_an_old_key_is_not_found()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User user) = await TestTokens.MintAsync(factory);
        (_, User stranger) = await TestTokens.MintAsync(factory);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);
        Guid personId = await WebTestClient.CreateAsync(web, "/api/persons", new { nameAsWritten = "Ana Reyes" }, ct);
        Guid sourceId = await WebTestClient.CreateAsync(web, "/api/sources", new { title = "Photo of Ana Reyes" }, ct);
        Guid fileId = await TestMedia.UploadToSourceAsync(web, sourceId, null, TestImages.Jpeg(2000, 1500), "ana.jpg", ct);
        byte[] first = TestImages.Jpeg(512, 512);
        byte[] second = TestImages.Jpeg(256, 256);
        string firstKey = Convert.ToHexStringLower(SHA256.HashData(first));
        string secondKey = Convert.ToHexStringLower(SHA256.HashData(second));
        Assert.Equal(HttpStatusCode.OK, (await TestMedia.PhotoFormAsync(web, personId, first, fileId, null, (0, 0, 1, 1), ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await TestMedia.PhotoFormAsync(web, personId, second, fileId, null, (0, 0, 1, 1), ct)).StatusCode);

        using HttpClient other = await WebTestClient.SignedInAsync(factory, stranger.Id);
        HttpResponseMessage served = await other.GetAsync($"/api/persons/{personId}/photo/{secondKey}", ct);
        Assert.Equal(HttpStatusCode.OK, served.StatusCode);
        Assert.Equal("image/jpeg", served.Content.Headers.ContentType!.MediaType);
        Assert.Equal(second, await served.Content.ReadAsByteArrayAsync(ct));
        Assert.Equal("nosniff", served.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("inline", served.Content.Headers.ContentDisposition!.DispositionType);

        HttpResponseMessage old = await other.GetAsync($"/api/persons/{personId}/photo/{firstKey}", ct);
        Assert.Equal(HttpStatusCode.NotFound, old.StatusCode);
        Assert.Equal("media_not_found", (await old.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
        HttpResponseMessage noPerson = await other.GetAsync($"/api/persons/{Guid.NewGuid()}/photo/{secondKey}", ct);
        Assert.Equal(HttpStatusCode.NotFound, noPerson.StatusCode);
        Assert.Equal("person_not_found", (await noPerson.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());

        using HttpClient anonymous = WebTestClient.Anonymous(factory);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync($"/api/persons/{personId}/photo/{secondKey}", ct)).StatusCode);
    }

    [Fact]
    public async Task Photo_choices_put_the_current_original_first_then_images_naming_the_person_then_files_of_their_sources_then_the_rest_newest_first()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);
        Guid ana = await WebTestClient.CreateAsync(web, "/api/persons", new { nameAsWritten = "Ana Reyes" }, ct);
        Guid luis = await WebTestClient.CreateAsync(web, "/api/persons", new { nameAsWritten = "Luis Cruz" }, ct);

        async Task<Guid> SourceAsync(string title) => await WebTestClient.CreateAsync(web, "/api/sources", new { title }, ct);

        async Task<(Guid CitationId, Guid SourceId)> CitationNamingAsync(string title, Guid personId)
        {
            JsonElement bundle = await McpTestClient.CallOkAsync(
                client,
                "add_citation",
                $$$"""
                {
                  "source": {"title": "{{{title}}}"},
                  "citation": {"locator": "no. 1"},
                  "names": [{"ref": "a", "nameAsWritten": "Named", "personId": "{{{personId}}}"}]
                }
                """,
                ct);
            return (bundle.GetProperty("citationId").GetGuid(), bundle.GetProperty("sourceId").GetGuid());
        }

        async Task<Guid> ImageAsync(Guid citationId, byte[] bytes, string fileName, string? name)
        {
            HttpResponseMessage response = await WebTestClient.SendBytesAsync(
                web,
                $"/api/citations/{citationId}/media?fileName={Uri.EscapeDataString(fileName)}{(name is null ? "" : $"&name={Uri.EscapeDataString(name)}")}",
                bytes,
                "image/png",
                true,
                ct);
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("id").GetGuid();
        }

        async Task<List<Guid>> ChoicesAsync(Guid personId, string query = "", int? limit = null)
        {
            JsonElement result = await WebTestClient.GetOkAsync(web, $"/api/persons/{personId}/photo-choices{query}{(limit is null ? "" : (query.Length == 0 ? "?" : "&") + "limit=" + limit)}", ct);
            return result.GetProperty("choices").EnumerateArray().Select(c => c.GetProperty("id").GetGuid()).ToList();
        }

        Guid unrelatedOne = await SourceAsync("Unrelated one");
        Guid r1 = await TestMedia.UploadToSourceAsync(web, unrelatedOne, null, TestImages.Jpeg(100, 100), "r1.jpg", ct);
        (Guid citationId, Guid registerId) = await CitationNamingAsync("Parish register of Tondo", ana);
        Guid i1 = await ImageAsync(citationId, TestImages.Png(20), "page.png", "baptism entry");
        Guid f1 = await TestMedia.UploadToSourceAsync(web, registerId, null, TestImages.Jpeg(101, 100), "f1.jpg", ct);
        Guid unrelatedTwo = await SourceAsync("Unrelated two");
        byte[] r2Bytes = TestImages.Jpeg(102, 100);
        Guid r2 = await TestMedia.UploadToSourceAsync(web, unrelatedTwo, null, r2Bytes, "r2.jpg", ct);
        await TestMedia.UploadToSourceAsync(web, unrelatedTwo, null, "%PDF-1.4 test"u8.ToArray(), "scan.pdf", ct);

        await using (AsyncServiceScope scope = factory.Services.CreateAsyncScope())
        {
            Actor actor = await TestActors.ForUserAsync(scope.ServiceProvider, user.UserName!, ct);
            await TestWrites.RunAsync(
                scope.ServiceProvider,
                actor,
                (writes, token) => writes.CreateSourceFileAsync(unrelatedTwo, null, "image/png", 52_428_801, new string('b', 64), null, "huge.png", token),
                ct);
        }

        Assert.Equal(HttpStatusCode.OK, (await TestMedia.PhotoFormAsync(web, ana, TestImages.Jpeg(512, 512), r1, null, (0, 0, 1, 1), ct)).StatusCode);

        Assert.Equal([r1, i1, f1, r2], await ChoicesAsync(ana));
        Assert.Equal([i1], await ChoicesAsync(ana, "?q=baptism"));
        Assert.Equal([i1, f1], await ChoicesAsync(ana, "?q=tondo"));
        Assert.Equal([r2], await ChoicesAsync(ana, $"?sha256={Convert.ToHexStringLower(SHA256.HashData(r2Bytes))}"));
        Assert.Equal([r1, i1], await ChoicesAsync(ana, limit: 2));
        JsonElement truncated = await WebTestClient.GetOkAsync(web, $"/api/persons/{ana}/photo-choices?limit=2", ct);
        Assert.True(truncated.GetProperty("truncated").GetBoolean());
        JsonElement whole = await WebTestClient.GetOkAsync(web, $"/api/persons/{ana}/photo-choices", ct);
        Assert.False(whole.GetProperty("truncated").GetBoolean());
        JsonElement first = whole.GetProperty("choices")[0];
        Assert.Equal("file", first.GetProperty("kind").GetString());
        Assert.Equal("r1.jpg", first.GetProperty("untrusted").GetProperty("name").GetString());
        Assert.Equal("Unrelated one", first.GetProperty("untrusted").GetProperty("sourceTitle").GetString());

        // Identical bytes are one choice, held by the highest-ranked row left after the search.
        byte[] shared = TestImages.Png(30);
        (Guid luisCitation, _) = await CitationNamingAsync("Baptisms of Manila", luis);
        Guid i2 = await ImageAsync(luisCitation, shared, "i2.png", null);
        Guid cabinet = await SourceAsync("Cabinet cards");
        Guid f2 = await TestMedia.UploadToSourceAsync(web, cabinet, null, shared, "f2.png", ct);
        List<Guid> forLuis = await ChoicesAsync(luis);
        Assert.Equal(i2, forLuis[0]);
        Assert.DoesNotContain(f2, forLuis);
        Assert.Equal([f2], await ChoicesAsync(luis, "?q=cabinet"));

        HttpResponseMessage bad = await web.GetAsync($"/api/persons/{ana}/photo-choices?sha256=abc", ct);
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.Equal("invalid_value", (await bad.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
        HttpResponseMessage noPerson = await web.GetAsync($"/api/persons/{Guid.NewGuid()}/photo-choices", ct);
        Assert.Equal(HttpStatusCode.NotFound, noPerson.StatusCode);
        Assert.Equal("person_not_found", (await noPerson.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Photo_choices_answer_only_editors_and_admins()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User editor) = await TestTokens.MintAsync(factory, role: UserRole.Editor);
        (_, User admin) = await TestTokens.MintAsync(factory, role: UserRole.Admin);
        (_, User viewer) = await TestTokens.MintAsync(factory, role: UserRole.Viewer);
        using HttpClient editorWeb = await WebTestClient.SignedInAsync(factory, editor.Id);
        using HttpClient adminWeb = await WebTestClient.SignedInAsync(factory, admin.Id);
        using HttpClient viewerWeb = await WebTestClient.SignedInAsync(factory, viewer.Id);
        using HttpClient anonymous = WebTestClient.Anonymous(factory);
        Guid personId = await WebTestClient.CreateAsync(editorWeb, "/api/persons", new { nameAsWritten = "Ana Reyes" }, ct);
        Assert.Equal(HttpStatusCode.NoContent, (await WebTestClient.SendJsonAsync(adminWeb, HttpMethod.Put, "/api/admin/access", new { publicAccess = true }, ct)).StatusCode);
        string url = $"/api/persons/{personId}/photo-choices";

        await WebTestClient.GetOkAsync(editorWeb, url, ct);
        await WebTestClient.GetOkAsync(adminWeb, url, ct);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewerWeb.GetAsync(url, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(url, ct)).StatusCode);
    }
}
