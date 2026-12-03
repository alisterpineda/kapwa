using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Kapwa.Core;
using Kapwa.Core.Model;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Kapwa.Tests;

public class RestEntryEditTests(PostgresFixture postgres)
{
    [Fact]
    public async Task A_citation_is_created_by_hand_under_a_new_or_an_existing_source_and_both_are_edited()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User user, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, object? body) => WebTestClient.SendJsonAsync(web, method, url, body, ct);
        Task<JsonElement> CitationAsync(Guid id) => WebTestClient.GetOkAsync(web, $"/api/citations/{id}", ct);
        async Task<JsonElement> BodyAsync(HttpResponseMessage response) => await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        async Task<int> CitationCountAsync()
        {
            using IServiceScope scope = factory.Services.CreateScope();
            return await scope.ServiceProvider.GetRequiredService<KapwaDbContext>().Citations.CountAsync(ct);
        }

        // A new source under a new repository, with every locator field and notes.
        HttpResponseMessage created = await SendAsync(HttpMethod.Post, "/api/citations", new
        {
            source = new { title = "Loon. Baptisms 1900–1905", repositoryName = "FamilySearch" },
            citation = new { folio = "4", folioSide = "verso", entryNumber = "3", film = "007", imageNumber = "12", notes = "Seen at the archive." },
        });
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        JsonElement first = await BodyAsync(created);
        Guid firstId = first.GetProperty("id").GetGuid();
        Guid sourceId = first.GetProperty("sourceId").GetGuid();

        JsonElement read = await CitationAsync(firstId);
        Assert.Equal("verso", read.GetProperty("folioSide").GetString());
        JsonElement text = read.GetProperty("untrusted");
        Assert.Equal("4", text.GetProperty("folio").GetString());
        Assert.Equal("3", text.GetProperty("entryNumber").GetString());
        Assert.Equal("007", text.GetProperty("film").GetString());
        Assert.Equal("12", text.GetProperty("imageNumber").GetString());
        Assert.Equal("Seen at the archive.", text.GetProperty("notes").GetString());
        Assert.Empty(read.GetProperty("names").EnumerateArray());
        Assert.Empty(read.GetProperty("cites").EnumerateArray());
        Assert.Equal(sourceId, read.GetProperty("source").GetProperty("id").GetGuid());
        Assert.Equal("FamilySearch", read.GetProperty("source").GetProperty("untrusted").GetProperty("repositoryName").GetString());

        // An existing source takes a second entry.
        HttpResponseMessage second = await SendAsync(HttpMethod.Post, "/api/citations", new
        {
            sourceId,
            citation = new { entryNumber = "4", film = "007", imageNumber = "12" },
        });
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        JsonElement secondBody = await BodyAsync(second);
        Guid secondId = secondBody.GetProperty("id").GetGuid();
        Assert.Equal(sourceId, secondBody.GetProperty("sourceId").GetGuid());

        // A second new source finds the repository it names.
        HttpResponseMessage marriages = await SendAsync(HttpMethod.Post, "/api/citations", new
        {
            source = new { title = "Loon. Marriages 1900–1905", repositoryName = "FamilySearch" },
            citation = new { entryNumber = "1", film = "008", imageNumber = "2" },
        });
        Assert.Equal(HttpStatusCode.OK, marriages.StatusCode);
        Guid marriagesCitation = (await BodyAsync(marriages)).GetProperty("id").GetGuid();
        Assert.Equal("FamilySearch", (await CitationAsync(marriagesCitation)).GetProperty("source").GetProperty("untrusted").GetProperty("repositoryName").GetString());
        using (IServiceScope scope = factory.Services.CreateScope())
        {
            Assert.Equal(1, await scope.ServiceProvider.GetRequiredService<KapwaDbContext>().Repositories.CountAsync(ct));
        }

        // The natural key is kept.
        int before = await CitationCountAsync();
        HttpResponseMessage repeated = await SendAsync(HttpMethod.Post, "/api/citations", new
        {
            sourceId,
            citation = new { entryNumber = "3", film = "007", imageNumber = "12" },
        });
        Assert.Equal(HttpStatusCode.BadRequest, repeated.StatusCode);
        Assert.Equal("citation_exists", (await BodyAsync(repeated)).GetProperty("code").GetString());
        HttpResponseMessage keyless = await SendAsync(HttpMethod.Post, "/api/citations", new
        {
            sourceId,
            citation = new { film = "007", imageNumber = "12" },
        });
        Assert.Equal(HttpStatusCode.BadRequest, keyless.StatusCode);
        Assert.Equal("natural_key_required", (await BodyAsync(keyless)).GetProperty("code").GetString());
        Assert.Equal(before, await CitationCountAsync());

        // Giving both or neither source is refused.
        HttpResponseMessage neither = await SendAsync(HttpMethod.Post, "/api/citations", new { citation = new { entryNumber = "9", film = "1", imageNumber = "1" } });
        Assert.Equal(HttpStatusCode.BadRequest, neither.StatusCode);
        Assert.Equal("invalid_value", (await BodyAsync(neither)).GetProperty("code").GetString());

        // The citation is edited and keeps what the edit leaves alone.
        HttpResponseMessage edited = await SendAsync(HttpMethod.Put, $"/api/citations/{firstId}", new
        {
            folio = "5",
            folioSide = "verso",
            entryNumber = "3",
            film = "007",
            imageNumber = "12",
            notes = "Checked again.",
        });
        Assert.Equal(HttpStatusCode.NoContent, edited.StatusCode);
        JsonElement afterEdit = (await CitationAsync(firstId)).GetProperty("untrusted");
        Assert.Equal("5", afterEdit.GetProperty("folio").GetString());
        Assert.Equal("Checked again.", afterEdit.GetProperty("notes").GetString());
        Assert.Equal("3", afterEdit.GetProperty("entryNumber").GetString());

        // The source's title changes on both pages and its repository stays.
        HttpResponseMessage retitled = await SendAsync(HttpMethod.Put, $"/api/sources/{sourceId}", new { title = "Loon. Baptisms", notes = "Bound volume." });
        Assert.Equal(HttpStatusCode.NoContent, retitled.StatusCode);
        foreach (Guid id in new[] { firstId, secondId })
        {
            JsonElement source = (await CitationAsync(id)).GetProperty("source").GetProperty("untrusted");
            Assert.Equal("Loon. Baptisms", source.GetProperty("title").GetString());
            Assert.Equal("Bound volume.", source.GetProperty("notes").GetString());
            Assert.Equal("FamilySearch", source.GetProperty("repositoryName").GetString());
        }

        HttpResponseMessage missing = await SendAsync(HttpMethod.Put, $"/api/sources/{Guid.NewGuid()}", new { title = "Nothing" });
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);

        JsonElement found = await WebTestClient.GetOkAsync(web, "/api/search?kind=source&q=loon", ct);
        Assert.Contains(sourceId, found.GetProperty("results").EnumerateArray().Select(h => h.GetProperty("id").GetGuid()));

        using (IServiceScope scope = factory.Services.CreateScope())
        {
            KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
            List<AuditEntry> rows = await db.AuditEntries.ToListAsync(ct);
            Assert.All(rows, r => Assert.Equal("web", r.ClientName));
        }
    }
}
