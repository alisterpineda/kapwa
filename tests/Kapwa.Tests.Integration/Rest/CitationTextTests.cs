using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Kapwa.Core;
using Kapwa.Core.Model;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Kapwa.Tests.Integration.Rest;

public class CitationTextTests(PostgresFixture postgres)
{
    private const string Transcription = "Die 3 Maii\nbaptizavi Josephum";

    private static Task<HttpResponseMessage> PutAsync(HttpClient web, Guid citationId, object body, CancellationToken ct) =>
        WebTestClient.SendJsonAsync(web, HttpMethod.Put, $"/api/citations/{citationId}", body, ct);

    private static async Task<string?> CodeAsync(HttpResponseMessage response, CancellationToken ct) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString();

    private static (string Language, string Text, bool Changed)[] TranslationsOf(JsonElement citation) =>
        [.. citation.GetProperty("translations").EnumerateArray().Select(t =>
            (t.GetProperty("language").GetString()!, t.GetProperty("untrusted").GetProperty("text").GetString()!, t.GetProperty("transcriptionChanged").GetBoolean()))];

    [Fact]
    public async Task A_save_writes_the_transcription_and_translations_it_names_and_leaves_the_rest()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User user) = await TestTokens.MintAsync(factory);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        HttpResponseMessage created = await WebTestClient.SendJsonAsync(web, HttpMethod.Post, "/api/citations", new
        {
            source = new { title = "Loon. Baptisms 1917" },
            citation = new
            {
                locator = "f. 84",
                transcription = Transcription,
                translations = new[] { new { language = "EN", text = "On the 3rd of May" }, new { language = "la", text = "Die tertia Maii" } },
            },
        }, ct);
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        Guid citationId = (await created.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("citationId").GetGuid();

        JsonElement read = await WebTestClient.GetOkAsync(web, $"/api/citations/{citationId}", ct);
        Assert.Equal(Transcription, read.GetProperty("untrusted").GetProperty("transcription").GetString());
        Assert.Equal([("en", "On the 3rd of May", false), ("la", "Die tertia Maii", false)], TranslationsOf(read));
        Guid englishId = read.GetProperty("translations")[0].GetProperty("id").GetGuid();

        // A save names only la: en keeps its text and its ID.
        Assert.Equal(HttpStatusCode.NoContent, (await PutAsync(web, citationId, new
        {
            citation = new { locator = "f. 84", transcription = Transcription, translations = new[] { new { language = "la", text = "Die tertia mensis Maii" } } },
        }, ct)).StatusCode);
        read = await WebTestClient.GetOkAsync(web, $"/api/citations/{citationId}", ct);
        Assert.Equal([("en", "On the 3rd of May", false), ("la", "Die tertia mensis Maii", false)], TranslationsOf(read));
        Assert.Equal(englishId, read.GetProperty("translations")[0].GetProperty("id").GetGuid());

        // A new transcription with no translations leaves both read as out of date.
        const string changed = "Die 4 Maii\nbaptizavi Josephum";
        Assert.Equal(HttpStatusCode.NoContent, (await PutAsync(web, citationId, new { citation = new { locator = "f. 84", transcription = changed } }, ct)).StatusCode);
        read = await WebTestClient.GetOkAsync(web, $"/api/citations/{citationId}", ct);
        Assert.Equal(changed, read.GetProperty("untrusted").GetProperty("transcription").GetString());
        Assert.Equal([("en", "On the 3rd of May", true), ("la", "Die tertia mensis Maii", true)], TranslationsOf(read));

        // Naming en again with its text, though the transcription is unchanged, says it matches; la stays out of date.
        Assert.Equal(HttpStatusCode.NoContent, (await PutAsync(web, citationId, new
        {
            citation = new { locator = "f. 84", transcription = changed, translations = new[] { new { language = "en", text = "On the 3rd of May" } } },
        }, ct)).StatusCode);
        read = await WebTestClient.GetOkAsync(web, $"/api/citations/{citationId}", ct);
        Assert.Equal([("en", "On the 3rd of May", false), ("la", "Die tertia mensis Maii", true)], TranslationsOf(read));

        // A translation is removed by its language.
        Assert.Equal(HttpStatusCode.NoContent, (await PutAsync(web, citationId, new
        {
            citation = new { locator = "f. 84", transcription = changed },
            remove = new { translationLanguages = new[] { "la" } },
        }, ct)).StatusCode);
        read = await WebTestClient.GetOkAsync(web, $"/api/citations/{citationId}", ct);
        Assert.Equal([("en", "On the 3rd of May", false)], TranslationsOf(read));

        // Emptying the transcription while a translation is live is refused and writes nothing.
        HttpResponseMessage emptied = await PutAsync(web, citationId, new { citation = new { locator = "f. 85" } }, ct);
        Assert.Equal(HttpStatusCode.BadRequest, emptied.StatusCode);
        Assert.Equal("translation_needs_transcription", await CodeAsync(emptied, ct));
        read = await WebTestClient.GetOkAsync(web, $"/api/citations/{citationId}", ct);
        Assert.Equal(changed, read.GetProperty("untrusted").GetProperty("transcription").GetString());
        Assert.Equal("f. 84", read.GetProperty("untrusted").GetProperty("locator").GetString());

        // A language with a region, a language given twice, and a language both written and removed.
        HttpResponseMessage region = await PutAsync(web, citationId, new
        {
            citation = new { locator = "f. 84", transcription = changed, translations = new[] { new { language = "pt-BR", text = "x" } } },
        }, ct);
        Assert.Equal(HttpStatusCode.BadRequest, region.StatusCode);
        Assert.Equal("invalid_language", await CodeAsync(region, ct));

        HttpResponseMessage twice = await PutAsync(web, citationId, new
        {
            citation = new { locator = "f. 84", transcription = changed, translations = new[] { new { language = "en", text = "a" }, new { language = "EN", text = "b" } } },
        }, ct);
        Assert.Equal(HttpStatusCode.BadRequest, twice.StatusCode);
        Assert.Equal("invalid_value", await CodeAsync(twice, ct));

        HttpResponseMessage both = await PutAsync(web, citationId, new
        {
            citation = new { locator = "f. 84", transcription = changed, translations = new[] { new { language = "en", text = "a" } } },
            remove = new { translationLanguages = new[] { "en" } },
        }, ct);
        Assert.Equal(HttpStatusCode.BadRequest, both.StatusCode);
        Assert.Equal("invalid_value", await CodeAsync(both, ct));

        HttpResponseMessage unknown = await PutAsync(web, citationId, new
        {
            citation = new { locator = "f. 84", transcription = changed },
            remove = new { translationLanguages = new[] { "fr" } },
        }, ct);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal("record_not_found", await CodeAsync(unknown, ct));

        // A stored translation the registry no longer accepts still reads, named by its tag, and is removed by its tag.
        await new TestDb(connectionString).ExecuteAsync(
            """
            INSERT INTO "CitationTranslations" ("Id", "Version", "CreatedAt", "CitationId", "Language", "Text", "SearchText", "TranscriptionRevision")
            VALUES (@id, 1, now(), @citation, 'iw', 'Old Hebrew tag', 'old hebrew tag', 0)
            """,
            ct,
            ("id", Guid.CreateVersion7()),
            ("citation", citationId));

        read = await WebTestClient.GetOkAsync(web, $"/api/citations/{citationId}", ct);
        JsonElement legacy = read.GetProperty("translations").EnumerateArray().Single(t => t.GetProperty("language").GetString() == "iw");
        Assert.Equal("iw", legacy.GetProperty("languageName").GetString());

        HttpResponseMessage rewritten = await PutAsync(web, citationId, new
        {
            citation = new { locator = "f. 84", transcription = changed, translations = new[] { new { language = "iw", text = "again" } } },
        }, ct);
        Assert.Equal(HttpStatusCode.BadRequest, rewritten.StatusCode);
        Assert.Equal("invalid_language", await CodeAsync(rewritten, ct));

        Assert.Equal(HttpStatusCode.NoContent, (await PutAsync(web, citationId, new
        {
            citation = new { locator = "f. 84", transcription = changed },
            remove = new { translationLanguages = new[] { "IW" } },
        }, ct)).StatusCode);
        read = await WebTestClient.GetOkAsync(web, $"/api/citations/{citationId}", ct);
        Assert.Equal(["en"], TranslationsOf(read).Select(t => t.Language).ToArray());
    }

    [Fact]
    public async Task Deleting_a_citation_deletes_its_translations()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User user) = await TestTokens.MintAsync(factory);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        HttpResponseMessage created = await WebTestClient.SendJsonAsync(web, HttpMethod.Post, "/api/citations", new
        {
            source = new { title = "Loon. Baptisms 1917" },
            citation = new
            {
                transcription = Transcription,
                translations = new[] { new { language = "en", text = "On the 3rd of May" }, new { language = "la", text = "Die tertia Maii" } },
            },
        }, ct);
        Guid citationId = (await created.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("citationId").GetGuid();

        HttpResponseMessage deleted = await WebTestClient.SendJsonAsync(web, HttpMethod.Delete, $"/api/citations/{citationId}?factsAndRelationships=keep", null, ct);
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);

        await using AsyncServiceScope scope = factory.Services.CreateAsyncScope();
        KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
        List<CitationTranslation> translations = await db.CitationTranslations.IgnoreQueryFilters().Where(t => t.CitationId == citationId).ToListAsync(ct);
        Assert.Equal(2, translations.Count);
        Assert.All(translations, t => Assert.NotNull(t.DeletedAt));

        Guid batch = (await db.AuditEntries.SingleAsync(a => a.RecordType == "citation" && a.RecordId == citationId && a.OperationType == AuditOperationType.Delete, ct)).BatchId;
        List<AuditEntry> audited = await db.AuditEntries
            .Where(a => a.RecordType == "citation_translation" && a.OperationType == AuditOperationType.Delete)
            .ToListAsync(ct);
        Assert.Equal(translations.Select(t => t.Id).Order(), audited.Select(a => a.RecordId).Order());
        Assert.All(audited, a => Assert.Equal(batch, a.BatchId));
    }
}
