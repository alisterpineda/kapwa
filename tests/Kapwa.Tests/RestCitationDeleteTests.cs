using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Kapwa.Core;
using Kapwa.Core.Model;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using ModelContextProtocol.Client;

using Xunit;

namespace Kapwa.Tests;

public class RestCitationDeleteTests(PostgresFixture postgres)
{
    private static Guid[] CitationIds(JsonElement result) =>
        result.GetProperty("results").EnumerateArray().Select(h => h.GetProperty("citationId").GetGuid()).ToArray();

    private static string WithoutCounts(string json) => System.Text.RegularExpressions.Regex.Replace(json, "\"citedByCount\":\\d+", "\"citedByCount\":0");

    private static JsonElement[] Facts(JsonElement person, string type) =>
        person.GetProperty("facts").EnumerateArray().Where(f => f.GetProperty("type").GetString() == type).ToArray();

    [Fact]
    public async Task A_deleted_citation_goes_with_its_names_citations_and_images_and_leaves_the_tree()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        LoadedCitation baptism = await TestCitations.LoadBaptismAsync(client, ct);
        LoadedCitation marriage = await TestCitations.LoadMarriageAsync(client, ct);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        ByteArrayContent image = new(TestMedia.Png());
        image.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/png");
        HttpResponseMessage attached = await WebTestClient.SendAsync(web, HttpMethod.Post, $"/api/citations/{baptism.CitationId}/media", image, true, ct);
        Assert.Equal(HttpStatusCode.OK, attached.StatusCode);
        Guid mediaId = (await attached.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("id").GetGuid();

        JsonElement before = await WebTestClient.GetOkAsync(web, $"/api/citations/{baptism.CitationId}", ct);
        Guid sourceId = before.GetProperty("source").GetProperty("id").GetGuid();
        string sourceTitle = before.GetProperty("source").GetProperty("untrusted").GetProperty("title").GetString()!;
        JsonElement marriageBefore = await WebTestClient.GetOkAsync(web, $"/api/citations/{marriage.CitationId}", ct);
        Assert.Equal([baptism.CitationId], CitationIds(await WebTestClient.GetOkAsync(web, "/api/citations?q=Pantillana", ct)));

        HttpResponseMessage deleted = await WebTestClient.SendJsonAsync(web, HttpMethod.Delete, $"/api/citations/{baptism.CitationId}", null, ct);
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);

        Assert.Equal(HttpStatusCode.NotFound, (await web.GetAsync($"/api/citations/{baptism.CitationId}", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await web.GetAsync($"/api/media/{mediaId}", ct)).StatusCode);
        Assert.Equal([marriage.CitationId], CitationIds(await WebTestClient.GetOkAsync(web, "/api/citations", ct)));
        Assert.Empty(CitationIds(await WebTestClient.GetOkAsync(web, "/api/citations?q=Pantillana", ct)));
        JsonElement found = await WebTestClient.GetOkAsync(web, $"/api/search?kind=source&q={Uri.EscapeDataString(sourceTitle.Split(' ')[0])}", ct);
        Assert.Contains(sourceId, found.GetProperty("results").EnumerateArray().Select(h => h.GetProperty("id").GetGuid()));

        JsonElement child = await WebTestClient.GetOkAsync(web, $"/api/persons/{baptism.Persons["child"]}", ct);
        JsonElement baptismFact = Assert.Single(Facts(child, "baptism"));
        Assert.True(baptismFact.GetProperty("unsourced").GetBoolean());
        JsonElement antonio = await WebTestClient.GetOkAsync(web, $"/api/persons/{baptism.Persons["father"]}", ct);
        Assert.DoesNotContain(baptism.CitationId, antonio.GetProperty("namedIn").EnumerateArray().Select(e => e.GetProperty("citationId").GetGuid()));

        // Only how many citations cite a shared parent line changes; everything else the marriage reads is as before.
        Assert.Equal(
            WithoutCounts(marriageBefore.GetRawText()),
            WithoutCounts((await WebTestClient.GetOkAsync(web, $"/api/citations/{marriage.CitationId}", ct)).GetRawText()));

        using IServiceScope scope = factory.Services.CreateScope();
        KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
        List<CitationName> names = await db.CitationNames.IgnoreQueryFilters().Where(n => n.CitationId == baptism.CitationId).ToListAsync(ct);
        List<CitationLink> links = await db.CitationLinks.IgnoreQueryFilters().Where(l => l.CitationId == baptism.CitationId).ToListAsync(ct);
        List<MediaItem> media = await db.Media.IgnoreQueryFilters().Where(m => m.CitationId == baptism.CitationId).ToListAsync(ct);
        Assert.NotEmpty(names);
        Assert.NotEmpty(links);
        Assert.Single(media);
        Assert.All(names, n => Assert.NotNull(n.DeletedAt));
        Assert.All(links, l => Assert.NotNull(l.DeletedAt));
        Assert.All(media, m => Assert.NotNull(m.DeletedAt));
        Assert.NotNull((await db.Citations.IgnoreQueryFilters().SingleAsync(c => c.Id == baptism.CitationId, ct)).DeletedAt);

        List<AuditEntry> audit = await db.AuditEntries.Where(a => a.RecordId == baptism.CitationId && a.OperationType == AuditOperationType.Delete).ToListAsync(ct);
        Guid batchId = Assert.Single(audit).BatchId;
        HashSet<Guid> inBatch = [.. (await db.AuditEntries.Where(a => a.BatchId == batchId).ToListAsync(ct)).Select(a => a.RecordId)];
        Assert.All(names, n => Assert.Contains(n.Id, inBatch));
        Assert.All(links, l => Assert.Contains(l.Id, inBatch));
        Assert.All(media, m => Assert.Contains(m.Id, inBatch));
    }

    [Fact]
    public async Task A_citation_deleted_frees_its_record_ID()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User user, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);
        object body = new
        {
            source = new { title = "FamilySearch records" },
            citation = new { externalId = new { system = "familysearch", value = "1:1:TEST-DEL1" } },
            names = new object[] { new { @ref = "a", nameAsWritten = "Vicente" } },
        };

        HttpResponseMessage first = await WebTestClient.SendJsonAsync(web, HttpMethod.Post, "/api/citations", body, ct);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Guid firstId = (await first.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("citationId").GetGuid();

        Assert.Equal(HttpStatusCode.NoContent, (await WebTestClient.SendJsonAsync(web, HttpMethod.Delete, $"/api/citations/{firstId}", null, ct)).StatusCode);

        HttpResponseMessage second = await WebTestClient.SendJsonAsync(web, HttpMethod.Post, "/api/citations", body, ct);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.NotEqual(firstId, (await second.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("citationId").GetGuid());
    }

    [Fact]
    public async Task A_bundle_load_retried_after_its_citation_was_deleted_is_refused()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);
        const string arguments = """
            {"idempotencyKey": "load-1", "source": {"title": "Register"}, "citation": {"film": "F", "imageNumber": "1", "entryNumber": "1"}, "names": [{"ref": "a"}]}
            """;

        JsonElement loaded = await McpTestClient.CallOkAsync(client, "add_source_bundle", arguments, ct);
        Guid citationId = loaded.GetProperty("citationId").GetGuid();
        Assert.Equal(HttpStatusCode.NoContent, (await WebTestClient.SendJsonAsync(web, HttpMethod.Delete, $"/api/citations/{citationId}", null, ct)).StatusCode);

        await McpTestClient.AssertRefusedAsync(client, "add_source_bundle", arguments, "record_not_found", ct);

        Assert.Empty(CitationIds(await WebTestClient.GetOkAsync(web, "/api/citations", ct)));
    }

    [Fact]
    public async Task An_image_attach_retried_after_its_citation_was_deleted_is_refused()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);
        Guid citationId = await TestMedia.LoadCitationAsync(client, ct);
        string arguments = JsonSerializer.Serialize(new { citationId, data = Convert.ToBase64String(TestMedia.Png()), idempotencyKey = "attach-1" });

        JsonElement attached = await McpTestClient.CallOkAsync(client, "attach_media", arguments, ct);
        Guid mediaId = attached.GetProperty("mediaId").GetGuid();
        Assert.Equal(HttpStatusCode.NoContent, (await WebTestClient.SendJsonAsync(web, HttpMethod.Delete, $"/api/citations/{citationId}", null, ct)).StatusCode);

        await McpTestClient.AssertRefusedAsync(client, "attach_media", arguments, "record_not_found", ct);

        Assert.Equal(HttpStatusCode.NotFound, (await web.GetAsync($"/api/media/{mediaId}", ct)).StatusCode);
    }

    [Fact]
    public async Task Deleting_with_conclusions_removed_takes_only_what_the_citation_alone_supports()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        LoadedCitation baptism = await TestCitations.LoadBaptismAsync(client, ct);
        LoadedCitation marriage = await TestCitations.LoadMarriageAsync(client, ct);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        HttpResponseMessage refused = await WebTestClient.SendJsonAsync(web, HttpMethod.Delete, $"/api/citations/{baptism.CitationId}?conclusions=everything", null, ct);
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Equal("invalid_value", (await refused.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await WebTestClient.SendJsonAsync(web, HttpMethod.Delete, $"/api/citations/{Guid.NewGuid()}", null, ct)).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await WebTestClient.SendJsonAsync(web, HttpMethod.Delete, $"/api/citations/{baptism.CitationId}?conclusions=remove", null, ct)).StatusCode);

        JsonElement child = await WebTestClient.GetOkAsync(web, $"/api/persons/{baptism.Persons["child"]}", ct);
        Assert.Empty(Facts(child, "baptism"));
        Assert.Empty(child.GetProperty("relationships").EnumerateArray());

        JsonElement antonio = await WebTestClient.GetOkAsync(web, $"/api/persons/{marriage.Persons["groom"]}", ct);
        JsonElement[] parents = antonio.GetProperty("relationships").EnumerateArray()
            .Where(r => r.GetProperty("otherPerson").GetProperty("personId").GetGuid() is var other
                && (other == marriage.Persons["groomFather"] || other == marriage.Persons["groomMother"])).ToArray();
        Assert.Equal(2, parents.Length);
        Assert.All(parents, p => Assert.Equal(1, p.GetProperty("citations").GetArrayLength()));
    }
}
