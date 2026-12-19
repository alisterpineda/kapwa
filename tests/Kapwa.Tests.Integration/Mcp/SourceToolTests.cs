using System.Net;
using System.Text.Json;

using Kapwa.Core;
using Kapwa.Core.Model;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using ModelContextProtocol.Client;

using Xunit;

namespace Kapwa.Tests.Integration.Mcp;

public class SourceToolTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Update_source_changes_only_the_values_given_and_empties_only_those_cleared()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        Guid sourceId = await WebTestClient.CreateAsync(
            web, "/api/sources", new { title = "Register A", notes = "Parish: X", date = "1917", holdings = new[] { new { repositoryName = "Parish office" } } }, ct);
        Guid holdingId = Assert.Single((await GetSourceAsync(client, sourceId, ct)).GetProperty("holdings").EnumerateArray()).GetProperty("id").GetGuid();

        JsonElement updated = await McpTestClient.CallOkAsync(client, "update_source", $$$"""{"sourceId": "{{{sourceId}}}", "title": "Register B"}""", ct);
        Assert.Equal(sourceId, updated.GetProperty("id").GetGuid());
        Assert.NotEqual(Guid.Empty, updated.GetProperty("batchId").GetGuid());
        JsonElement read = await GetSourceAsync(client, sourceId, ct);
        Assert.Equal("Register B", read.GetProperty("untrusted").GetProperty("title").GetString());
        Assert.Equal("Parish: X", read.GetProperty("untrusted").GetProperty("notes").GetString());
        Assert.Equal("1917", read.GetProperty("date").GetProperty("normalized").GetString());
        Assert.Equal(holdingId, Assert.Single(read.GetProperty("holdings").EnumerateArray()).GetProperty("id").GetGuid());

        await McpTestClient.CallOkAsync(client, "update_source", $$$"""{"sourceId": "{{{sourceId}}}", "notes": "Parish: Y"}""", ct);
        read = await GetSourceAsync(client, sourceId, ct);
        Assert.Equal("Register B", read.GetProperty("untrusted").GetProperty("title").GetString());
        Assert.Equal("Parish: Y", read.GetProperty("untrusted").GetProperty("notes").GetString());
        Assert.Equal("1917", read.GetProperty("date").GetProperty("normalized").GetString());

        await McpTestClient.CallOkAsync(client, "update_source", $$$"""{"sourceId": "{{{sourceId}}}", "date": "1918-03"}""", ct);
        Assert.Equal("1918-03", (await GetSourceAsync(client, sourceId, ct)).GetProperty("date").GetProperty("normalized").GetString());

        await McpTestClient.CallOkAsync(client, "update_source", $$$"""{"sourceId": "{{{sourceId}}}", "clear": ["date"]}""", ct);
        read = await GetSourceAsync(client, sourceId, ct);
        Assert.True(!read.TryGetProperty("date", out JsonElement date) || date.ValueKind == JsonValueKind.Null);
        Assert.Equal("Parish: Y", read.GetProperty("untrusted").GetProperty("notes").GetString());

        await McpTestClient.CallOkAsync(client, "update_source", $$$"""{"sourceId": "{{{sourceId}}}", "clear": ["notes"]}""", ct);
        read = await GetSourceAsync(client, sourceId, ct);
        Assert.True(!read.GetProperty("untrusted").TryGetProperty("notes", out JsonElement notes) || notes.ValueKind == JsonValueKind.Null);
        Assert.Equal("Register B", read.GetProperty("untrusted").GetProperty("title").GetString());

        await McpTestClient.AssertRefusedAsync(
            client, "update_source", $$$"""{"sourceId": "{{{sourceId}}}", "notes": "x", "clear": ["notes"]}""", "invalid_value", ct);
        await McpTestClient.AssertRefusedAsync(
            client, "update_source", $$$"""{"sourceId": "{{{sourceId}}}", "clear": ["title"]}""", "invalid_value", ct);
        await McpTestClient.AssertRefusedAsync(
            client, "update_source", $$$"""{"sourceId": "{{{sourceId}}}", "title": " "}""", "invalid_text", ct);
        await McpTestClient.AssertRefusedAsync(
            client, "update_source", $$$"""{"sourceId": "{{{sourceId}}}", "date": "sometime"}""", "invalid_date", ct);
        await McpTestClient.AssertRefusedAsync(
            client, "update_source", $$$"""{"sourceId": "{{{Guid.NewGuid()}}}", "title": "x"}""", "record_not_found", ct);
        Assert.Equal("Register B", (await GetSourceAsync(client, sourceId, ct)).GetProperty("untrusted").GetProperty("title").GetString());
    }

    [Fact]
    public async Task Update_source_adds_changes_and_removes_holdings_in_one_batch()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);

        JsonElement loaded = await McpTestClient.CallOkAsync(
            client,
            "add_citation",
            """
            {
              "source": {"title": "Register", "holdings": [{"repositoryName": "FamilySearch", "url": "https://example.org/film"}]},
              "citation": {"locator": "no. 1", "repositories": [{"repositoryName": "FamilySearch", "url": "https://records.example/1"}]},
              "names": [{"ref": "first", "nameAsWritten": "Ana"}]
            }
            """,
            ct);
        Guid sourceId = loaded.GetProperty("sourceId").GetGuid();
        Guid familySearch = Assert.Single((await GetSourceAsync(client, sourceId, ct)).GetProperty("holdings").EnumerateArray()).GetProperty("id").GetGuid();

        long before = await AuditCountAsync(factory, ct);
        JsonElement done = await McpTestClient.CallOkAsync(
            client,
            "update_source",
            $$$"""
            {"sourceId": "{{{sourceId}}}", "notes": "Parish: X",
             "addHoldings": [{"repositoryName": "Parish archive", "note": "original register"}],
             "changeHoldings": [{"id": "{{{familySearch}}}", "note": "film 007768837"}]}
            """,
            ct);
        Guid batchId = done.GetProperty("batchId").GetGuid();
        using (IServiceScope scope = factory.Services.CreateScope())
        {
            KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
            long inBatch = await db.AuditEntries.LongCountAsync(r => r.BatchId == batchId, ct);
            Assert.True(inBatch >= 4);
            Assert.Equal(before + inBatch, await db.AuditEntries.LongCountAsync(ct));
        }

        JsonElement[] held = (await GetSourceAsync(client, sourceId, ct)).GetProperty("holdings").EnumerateArray().ToArray();
        Assert.Equal(2, held.Length);
        JsonElement fs = held.Single(h => h.GetProperty("id").GetGuid() == familySearch);
        Assert.Equal("film 007768837", fs.GetProperty("untrusted").GetProperty("note").GetString());
        JsonElement parish = held.Single(h => h.GetProperty("untrusted").GetProperty("repositoryName").GetString() == "Parish archive");
        Assert.Equal("original register", parish.GetProperty("untrusted").GetProperty("note").GetString());
        Guid parishId = parish.GetProperty("id").GetGuid();

        await McpTestClient.CallOkAsync(
            client, "update_source", $$$"""{"sourceId": "{{{sourceId}}}", "changeHoldings": [{"id": "{{{familySearch}}}", "clear": ["note"]}]}""", ct);
        fs = (await GetSourceAsync(client, sourceId, ct)).GetProperty("holdings").EnumerateArray().Single(h => h.GetProperty("id").GetGuid() == familySearch);
        Assert.True(!fs.GetProperty("untrusted").TryGetProperty("note", out JsonElement note) || note.ValueKind == JsonValueKind.Null);
        Assert.Equal("https://example.org/film", fs.GetProperty("untrusted").GetProperty("url").GetString());

        await McpTestClient.AssertRefusedAsync(
            client, "update_source", $$$"""{"sourceId": "{{{sourceId}}}", "addHoldings": [{"repositoryName": "Parish archive"}]}""", "holding_exists", ct);
        await McpTestClient.AssertRefusedAsync(
            client, "update_source", $$$"""{"sourceId": "{{{sourceId}}}", "removeHoldingIds": ["{{{familySearch}}}"]}""", "holding_in_use", ct);
        Assert.Equal(2, (await GetSourceAsync(client, sourceId, ct)).GetProperty("holdings").GetArrayLength());

        Guid other = (await McpTestClient.CallOkAsync(client, "add_citation", """{"source": {"title": "Other", "holdings": [{"repositoryName": "Elsewhere"}]}, "citation": {"locator": "no. 2"}, "names": [{"ref": "a", "nameAsWritten": "Luis"}]}""", ct)).GetProperty("sourceId").GetGuid();
        Guid foreign = Assert.Single((await GetSourceAsync(client, other, ct)).GetProperty("holdings").EnumerateArray()).GetProperty("id").GetGuid();
        await McpTestClient.AssertRefusedAsync(
            client, "update_source", $$$"""{"sourceId": "{{{sourceId}}}", "changeHoldings": [{"id": "{{{foreign}}}", "note": "x"}]}""", "record_not_found", ct);
        await McpTestClient.AssertRefusedAsync(
            client, "update_source", $$$"""{"sourceId": "{{{sourceId}}}", "removeHoldingIds": ["{{{foreign}}}"]}""", "record_not_found", ct);
        await McpTestClient.AssertRefusedAsync(
            client, "update_source", $$$"""{"sourceId": "{{{sourceId}}}", "changeHoldings": [{"id": "{{{parishId}}}", "note": "x"}], "removeHoldingIds": ["{{{parishId}}}"]}""", "invalid_value", ct);
        await McpTestClient.AssertRefusedAsync(
            client, "update_source", $$$"""{"sourceId": "{{{sourceId}}}", "changeHoldings": [{"id": "{{{foreign}}}", "note": "x"}], "removeHoldingIds": ["{{{foreign}}}"]}""", "invalid_value", ct);
        await McpTestClient.AssertRefusedAsync(
            client, "update_source", $$$"""{"sourceId": "{{{sourceId}}}", "removeHoldingIds": ["{{{foreign}}}", "{{{foreign}}}"]}""", "invalid_value", ct);
        Assert.Equal(2, (await GetSourceAsync(client, sourceId, ct)).GetProperty("holdings").GetArrayLength());

        await McpTestClient.CallOkAsync(client, "update_source", $$$"""{"sourceId": "{{{sourceId}}}", "removeHoldingIds": ["{{{parishId}}}"]}""", ct);
        Assert.Equal(familySearch, Assert.Single((await GetSourceAsync(client, sourceId, ct)).GetProperty("holdings").EnumerateArray()).GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task Removing_a_holding_through_update_source_keeps_the_sources_files()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        (Guid sourceId, Guid[] holdings) = await Rest.MediaTests.CreateSourceAsync(web, ["Archive A", "Parish B"], ct);
        Guid mediaId = await TestMedia.UploadToSourceAsync(web, sourceId, holdings[0], "%PDF-1.7 file"u8.ToArray(), "scan.pdf", ct);

        await McpTestClient.CallOkAsync(client, "update_source", $$$"""{"sourceId": "{{{sourceId}}}", "removeHoldingIds": ["{{{holdings[0]}}}"]}""", ct);

        JsonElement read = await GetSourceAsync(client, sourceId, ct);
        Assert.Equal(holdings[1], Assert.Single(read.GetProperty("holdings").EnumerateArray()).GetProperty("id").GetGuid());
        JsonElement file = Assert.Single(read.GetProperty("files").EnumerateArray());
        Assert.Equal(mediaId, file.GetProperty("mediaId").GetGuid());
        Assert.Empty(file.GetProperty("holdingIds").EnumerateArray());
    }

    [Fact]
    public async Task Delete_source_removes_a_source_with_its_holdings_and_refuses_one_with_a_citation_or_a_file()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        Guid sourceA = await WebTestClient.CreateAsync(
            web,
            "/api/sources",
            new { title = "Quillfeather ledger", holdings = new[] { new { repositoryName = "Parish office" }, new { repositoryName = "Diocese archive" } } },
            ct);
        Guid citationB = await TestMedia.LoadCitationAsync(client, ct);
        Guid sourceB = (await McpTestClient.CallOkAsync(client, "get_citation", $$$"""{"citationId": "{{{citationB}}}"}""", ct))
            .GetProperty("source").GetProperty("id").GetGuid();
        (Guid sourceC, Guid[] holdingsC) = await Rest.MediaTests.CreateSourceAsync(web, ["Archive C"], ct);
        Guid fileC = await TestMedia.UploadToSourceAsync(web, sourceC, holdingsC[0], "%PDF-1.7 file"u8.ToArray(), "scan.pdf", ct);

        const string searchQuillfeather = """{"kind": "source", "query": "Quillfeather"}""";
        Assert.Contains(
            (await McpTestClient.CallOkAsync(client, "search", searchQuillfeather, ct)).GetProperty("results").EnumerateArray(),
            h => h.GetProperty("id").GetGuid() == sourceA);
        Guid[] holdingsA = (await GetSourceAsync(client, sourceA, ct)).GetProperty("holdings").EnumerateArray().Select(h => h.GetProperty("id").GetGuid()).ToArray();
        Assert.Equal(2, holdingsA.Length);

        long before = await AuditCountAsync(factory, ct);
        await McpTestClient.AssertRefusedAsync(client, "delete_source", $$$"""{"sourceId": "{{{sourceB}}}"}""", "record_in_use", ct);
        await McpTestClient.AssertRefusedAsync(client, "delete_source", $$$"""{"sourceId": "{{{sourceC}}}"}""", "record_in_use", ct);
        Assert.Equal(before, await AuditCountAsync(factory, ct));
        Assert.NotEmpty((await GetSourceAsync(client, sourceB, ct)).GetProperty("holdings").EnumerateArray());
        Assert.Single((await GetSourceAsync(client, sourceC, ct)).GetProperty("holdings").EnumerateArray());

        JsonElement deleted = await McpTestClient.CallOkAsync(client, "delete_source", $$$"""{"sourceId": "{{{sourceA}}}"}""", ct);
        Guid batchId = deleted.GetProperty("batchId").GetGuid();
        Assert.NotEqual(Guid.Empty, batchId);
        await McpTestClient.AssertRefusedAsync(client, "get_source", $$$"""{"sourceId": "{{{sourceA}}}"}""", "source_not_found", ct);
        Assert.Empty((await McpTestClient.CallOkAsync(client, "search", searchQuillfeather, ct)).GetProperty("results").EnumerateArray());

        using (IServiceScope scope = factory.Services.CreateScope())
        {
            KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
            Assert.NotNull((await db.Sources.IgnoreQueryFilters().SingleAsync(s => s.Id == sourceA, ct)).DeletedAt);
            List<Holding> held = await db.Holdings.IgnoreQueryFilters().Where(h => h.SourceId == sourceA).ToListAsync(ct);
            Assert.Equal(2, held.Count);
            Assert.All(held, h => Assert.NotNull(h.DeletedAt));
            Assert.All(held.Select(h => h.RepositoryId), id => Assert.Null(db.Repositories.IgnoreQueryFilters().Single(r => r.Id == id).DeletedAt));

            List<AuditEntry> audits = await db.AuditEntries.Where(a => a.BatchId == batchId && a.OperationType == AuditOperationType.Delete).ToListAsync(ct);
            Assert.Equal(3, audits.Count);
            Assert.Contains(audits, a => a.RecordType == "source" && a.RecordId == sourceA);
            Assert.Equal(holdingsA.Order(), audits.Where(a => a.RecordType == "holding").Select(a => a.RecordId).Order());
        }

        await McpTestClient.AssertRefusedAsync(client, "delete_source", $$$"""{"sourceId": "{{{sourceA}}}"}""", "record_not_found", ct);

        Assert.Equal(HttpStatusCode.NoContent, (await WebTestClient.SendJsonAsync(web, HttpMethod.Delete, $"/api/media/{fileC}", null, ct)).StatusCode);
        await McpTestClient.CallOkAsync(client, "delete_source", $$$"""{"sourceId": "{{{sourceC}}}"}""", ct);
        await McpTestClient.AssertRefusedAsync(client, "get_source", $$$"""{"sourceId": "{{{sourceC}}}"}""", "source_not_found", ct);
    }

    private static async Task<long> AuditCountAsync(KapwaApiFactory factory, CancellationToken ct)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
        return await db.AuditEntries.LongCountAsync(ct);
    }

    private static Task<JsonElement> GetSourceAsync(McpClient client, Guid sourceId, CancellationToken ct) =>
        McpTestClient.CallOkAsync(client, "get_source", $$$"""{"sourceId": "{{{sourceId}}}"}""", ct);
}
