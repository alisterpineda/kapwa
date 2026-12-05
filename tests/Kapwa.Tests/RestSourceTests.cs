using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Kapwa.Core.Model;

using Xunit;

namespace Kapwa.Tests;

public class RestSourceTests(PostgresFixture postgres)
{
    private static object Locator(string externalId, string? book = null, string? folio = null, string? folioSide = null, string? entryNumber = null, string? film = null, string? imageNumber = null) =>
        new { book, folio, folioSide, entryNumber, film, imageNumber, externalId = new { system = "familysearch", value = externalId } };

    private static async Task<(Guid Id, Guid SourceId)> SaveCitationAsync(HttpClient web, object source, object citation, CancellationToken ct)
    {
        HttpResponseMessage created = await WebTestClient.SendJsonAsync(web, HttpMethod.Post, "/api/citations", source is Guid sourceId ? new { sourceId, citation } : new { source, citation }, ct);
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        JsonElement body = await created.Content.ReadFromJsonAsync<JsonElement>(ct);
        return (body.GetProperty("citationId").GetGuid(), body.GetProperty("sourceId").GetGuid());
    }

    [Fact]
    public async Task A_source_reads_with_its_title_repository_notes_and_only_its_own_citations()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User user, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        (Guid firstId, Guid sourceA) = await SaveCitationAsync(
            web,
            new { title = "Maribojoc. Baptisms 1900", holdings = new[] { new { repositoryName = "Diocese of Tagbilaran" } }, notes = "Bound volume" },
            Locator("a-1", book: "1", folio: "9", folioSide: "verso", entryNumber: "2", film: "007", imageNumber: "12"),
            ct);
        (Guid secondId, _) = await SaveCitationAsync(web, sourceA, Locator("a-2"), ct);
        (Guid otherId, Guid sourceB) = await SaveCitationAsync(web, new { title = "Loon. Burials 1901" }, Locator("b-1"), ct);
        Assert.NotEqual(sourceA, sourceB);

        foreach (string name in new[] { "Antonio", "Vicente", "Josefa", "Maria", "Pedro" })
        {
            HttpResponseMessage added = await WebTestClient.SendJsonAsync(web, HttpMethod.Post, $"/api/citations/{firstId}/names", new { nameAsWritten = name }, ct);
            Assert.Equal(HttpStatusCode.OK, added.StatusCode);
        }

        JsonElement page = await WebTestClient.GetOkAsync(web, $"/api/sources/{sourceA}", ct);
        Assert.Equal(sourceA, page.GetProperty("id").GetGuid());
        JsonElement untrusted = page.GetProperty("untrusted");
        Assert.Equal("Maribojoc. Baptisms 1900", untrusted.GetProperty("title").GetString());
        Assert.Equal("Diocese of Tagbilaran", page.GetProperty("holdings")[0].GetProperty("untrusted").GetProperty("repositoryName").GetString());
        Assert.Equal("Bound volume", untrusted.GetProperty("notes").GetString());

        Assert.False(page.TryGetProperty("entries", out _));
        JsonElement[] citations = page.GetProperty("citations").EnumerateArray().ToArray();
        Assert.Equal(
            new[] { firstId, secondId }.Order().ToArray(),
            citations.Select(e => e.GetProperty("citationId").GetGuid()).Order().ToArray());
        Assert.DoesNotContain(otherId, citations.Select(e => e.GetProperty("citationId").GetGuid()));

        JsonElement first = citations.Single(e => e.GetProperty("citationId").GetGuid() == firstId);
        Assert.Equal("verso", first.GetProperty("folioSide").GetString());
        JsonElement text = first.GetProperty("untrusted");
        Assert.Equal("1", text.GetProperty("book").GetString());
        Assert.Equal("9", text.GetProperty("folio").GetString());
        Assert.Equal("2", text.GetProperty("entryNumber").GetString());
        Assert.Equal("007", text.GetProperty("film").GetString());
        Assert.Equal("12", text.GetProperty("imageNumber").GetString());
        Assert.Equal(["Antonio", "Vicente", "Josefa", "Maria"], text.GetProperty("names").EnumerateArray().Select(n => n.GetString()).ToArray());

        HttpResponseMessage missing = await web.GetAsync($"/api/sources/{Guid.NewGuid()}", ct);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal("source_not_found", (await missing.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task A_source_and_a_citation_s_source_read_with_holdings_and_no_derived_from()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User user, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        (Guid citationId, Guid sourceId) = await SaveCitationAsync(
            web,
            new { title = "Maribojoc. Baptisms 1900", holdings = new[] { new { repositoryName = "FamilySearch", note = (string?)"film 1" } } },
            Locator("h-1"),
            ct);

        JsonElement page = await WebTestClient.GetOkAsync(web, $"/api/sources/{sourceId}", ct);
        JsonElement citation = await WebTestClient.GetOkAsync(web, $"/api/citations/{citationId}", ct);
        foreach (JsonElement source in new[] { page, citation.GetProperty("source") })
        {
            JsonElement holding = Assert.Single(source.GetProperty("holdings").EnumerateArray());
            Assert.NotEqual(Guid.Empty, holding.GetProperty("id").GetGuid());
            Assert.NotEqual(Guid.Empty, holding.GetProperty("repositoryId").GetGuid());
            Assert.Equal("FamilySearch", holding.GetProperty("untrusted").GetProperty("repositoryName").GetString());
            Assert.Equal("film 1", holding.GetProperty("untrusted").GetProperty("note").GetString());
            Assert.False(source.TryGetProperty("derivedFromSourceId", out _));
            Assert.False(source.GetProperty("untrusted").TryGetProperty("repositoryName", out _));
        }
    }

    [Fact]
    public async Task A_sources_citations_read_in_register_order_however_they_were_added()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User user, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        // The register order, as the values to send; a shuffled order of adding follows below.
        (string Key, string? Book, string? Folio, string? Side, string? EntryNumber)[] register =
        [
            ("e01", "1", "9", "verso", "2"),
            ("e02", "1", "10", "recto", "3"),
            ("e03", "1", "10", "recto", "12"),
            ("e04", "1", "10", "verso", "1"),
            ("e05", "1", "10", null, "1"),
            ("e06", "2", "1", null, null),
            ("e07", "10", "1", null, null),
            ("e08", null, "5", null, null),
            ("e09", null, "007", null, null),
            ("e10", null, "10", null, null),
            ("e11", null, "10a", null, null),
            ("e12", null, "10B", null, null),
            ("e13", null, "A1", null, null),
            ("e14", null, null, null, "7"),
            ("e15", null, null, null, null),
            ("e16", null, null, null, null),
        ];
        int[] addedOrder = [8, 2, 13, 5, 0, 11, 6, 3, 9, 1, 12, 4, 10, 7, 14, 15];

        Guid? sourceId = null;
        Dictionary<string, Guid> ids = [];
        foreach (int index in addedOrder)
        {
            var (key, book, folio, side, entryNumber) = register[index];
            object locator = Locator(key, book, folio, side, entryNumber);
            (Guid id, Guid source) = await SaveCitationAsync(web, sourceId is { } existing ? existing : new { title = "Register" }, locator, ct);
            sourceId ??= source;
            ids[key] = id;
        }

        JsonElement page = await WebTestClient.GetOkAsync(web, $"/api/sources/{sourceId}", ct);
        Assert.Equal(
            register.Select(r => ids[r.Key]).ToArray(),
            page.GetProperty("citations").EnumerateArray().Select(e => e.GetProperty("citationId").GetGuid()).ToArray());
    }

    [Fact]
    public async Task A_source_with_more_than_fifty_citations_reads_them_all()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User user, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        Guid? sourceId = null;
        for (int number = 51; number >= 1; number--)
        {
            (_, Guid source) = await SaveCitationAsync(web, sourceId is { } existing ? existing : new { title = "Long register" }, Locator($"n-{number}", entryNumber: number.ToString()), ct);
            sourceId ??= source;
        }

        JsonElement page = await WebTestClient.GetOkAsync(web, $"/api/sources/{sourceId}", ct);
        Assert.Equal(
            Enumerable.Range(1, 51).Select(n => n.ToString()).ToArray(),
            page.GetProperty("citations").EnumerateArray().Select(e => e.GetProperty("untrusted").GetProperty("entryNumber").GetString()!).ToArray());
    }

    [Fact]
    public async Task A_source_is_retitled_on_every_citation_under_it_and_keeps_its_repository()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User user, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        (Guid firstId, Guid sourceId) = await SaveCitationAsync(web, new { title = "Loon. Baptisms 1900", holdings = new[] { new { repositoryName = "FamilySearch" } } }, Locator("a-1", entryNumber: "1"), ct);
        (Guid secondId, _) = await SaveCitationAsync(web, sourceId, Locator("a-2", entryNumber: "2"), ct);

        HttpResponseMessage retitled = await WebTestClient.SendJsonAsync(web, HttpMethod.Put, $"/api/sources/{sourceId}", new { title = "Loon. Baptisms", notes = "Bound volume." }, ct);
        Assert.Equal(HttpStatusCode.NoContent, retitled.StatusCode);
        foreach (Guid id in new[] { firstId, secondId })
        {
            JsonElement source = (await WebTestClient.GetOkAsync(web, $"/api/citations/{id}", ct)).GetProperty("source");
            Assert.Equal("Loon. Baptisms", source.GetProperty("untrusted").GetProperty("title").GetString());
            Assert.Equal("Bound volume.", source.GetProperty("untrusted").GetProperty("notes").GetString());
            Assert.Equal("FamilySearch", source.GetProperty("holdings")[0].GetProperty("untrusted").GetProperty("repositoryName").GetString());
        }

        HttpResponseMessage missing = await WebTestClient.SendJsonAsync(web, HttpMethod.Put, $"/api/sources/{Guid.NewGuid()}", new { title = "Nothing" }, ct);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task A_source_is_created_on_its_own_with_its_holdings()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User user, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        Guid id = await WebTestClient.CreateAsync(
            web,
            "/api/sources",
            new
            {
                title = "Maribojoc. Marriages 1914",
                notes = "Bound register",
                holdings = new[] { new { repositoryName = "FamilySearch", note = (string?)"film 1" }, new { repositoryName = "Maribojoc parish", note = (string?)null } },
            },
            ct);

        JsonElement page = await WebTestClient.GetOkAsync(web, $"/api/sources/{id}", ct);
        Assert.Equal("Maribojoc. Marriages 1914", page.GetProperty("untrusted").GetProperty("title").GetString());
        Assert.Equal("Bound register", page.GetProperty("untrusted").GetProperty("notes").GetString());
        Assert.Equal(
            ["FamilySearch", "Maribojoc parish"],
            page.GetProperty("holdings").EnumerateArray().Select(h => h.GetProperty("untrusted").GetProperty("repositoryName").GetString()!).ToArray());
        Assert.Equal("film 1", page.GetProperty("holdings")[0].GetProperty("untrusted").GetProperty("note").GetString());
        Assert.Empty(page.GetProperty("citations").EnumerateArray());

        TestDb db = new(connectionString);
        long before = await db.CountAsync("""SELECT count(*) FROM "Sources" """, ct);
        HttpResponseMessage blank = await WebTestClient.SendJsonAsync(web, HttpMethod.Post, "/api/sources", new { title = "  " }, ct);
        Assert.Equal(HttpStatusCode.BadRequest, blank.StatusCode);
        Assert.Equal(before, await db.CountAsync("""SELECT count(*) FROM "Sources" """, ct));
    }

    [Fact]
    public async Task A_source_s_date_is_saved_read_back_and_cleared_when_left_out()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User user, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        Guid id = await WebTestClient.CreateAsync(web, "/api/sources", new { title = "Loon. Census" }, ct);

        HttpResponseMessage saved = await WebTestClient.SendJsonAsync(
            web, HttpMethod.Put, $"/api/sources/{id}", new { title = "Loon. Census", dateAsWritten = "Censo de 1903", date = "1903" }, ct);
        Assert.Equal(HttpStatusCode.NoContent, saved.StatusCode);
        JsonElement page = await WebTestClient.GetOkAsync(web, $"/api/sources/{id}", ct);
        Assert.Equal("1903", page.GetProperty("date").GetProperty("normalized").GetString());
        Assert.Equal("Censo de 1903", page.GetProperty("untrusted").GetProperty("dateAsWritten").GetString());

        saved = await WebTestClient.SendJsonAsync(web, HttpMethod.Put, $"/api/sources/{id}", new { title = "Loon. Census" }, ct);
        Assert.Equal(HttpStatusCode.NoContent, saved.StatusCode);
        page = await WebTestClient.GetOkAsync(web, $"/api/sources/{id}", ct);
        Assert.Equal(JsonValueKind.Null, page.GetProperty("date").ValueKind);
    }

    [Fact]
    public async Task Saving_a_source_makes_its_holdings_match_the_list_and_leaves_them_alone_without_one()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User user, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        Guid id = await WebTestClient.CreateAsync(
            web,
            "/api/sources",
            new { title = "Loon. Baptisms", holdings = new[] { new { repositoryName = "A", note = (string?)"original" }, new { repositoryName = "B", note = (string?)null } } },
            ct);
        JsonElement before = await WebTestClient.GetOkAsync(web, $"/api/sources/{id}", ct);
        Guid holdingA = before.GetProperty("holdings")[0].GetProperty("id").GetGuid();

        HttpResponseMessage saved = await WebTestClient.SendJsonAsync(
            web,
            HttpMethod.Put,
            $"/api/sources/{id}",
            new { title = "Loon. Baptisms 1900", notes = "Bound", holdings = new[] { new { repositoryName = "A", note = (string?)"film 1" }, new { repositoryName = "C", note = (string?)null } } },
            ct);
        Assert.Equal(HttpStatusCode.NoContent, saved.StatusCode);
        JsonElement after = await WebTestClient.GetOkAsync(web, $"/api/sources/{id}", ct);
        Assert.Equal("Loon. Baptisms 1900", after.GetProperty("untrusted").GetProperty("title").GetString());
        JsonElement[] holdings = after.GetProperty("holdings").EnumerateArray().ToArray();
        Assert.Equal(["A", "C"], holdings.Select(h => h.GetProperty("untrusted").GetProperty("repositoryName").GetString()!).ToArray());
        Assert.Equal("film 1", holdings[0].GetProperty("untrusted").GetProperty("note").GetString());
        Assert.Equal(holdingA, holdings[0].GetProperty("id").GetGuid());
        TestDb db = new(connectionString);
        Assert.Equal(1, await db.CountAsync("""SELECT count(*) FROM "Repositories" WHERE "Name" = 'B' AND "DeletedAt" IS NULL""", ct));

        HttpResponseMessage titleOnly = await WebTestClient.SendJsonAsync(web, HttpMethod.Put, $"/api/sources/{id}", new { title = "Loon. Baptisms 1901", notes = "Bound again" }, ct);
        Assert.Equal(HttpStatusCode.NoContent, titleOnly.StatusCode);
        JsonElement last = await WebTestClient.GetOkAsync(web, $"/api/sources/{id}", ct);
        Assert.Equal("Loon. Baptisms 1901", last.GetProperty("untrusted").GetProperty("title").GetString());
        Assert.Equal(
            holdings.Select(h => h.GetProperty("id").GetGuid()).ToArray(),
            last.GetProperty("holdings").EnumerateArray().Select(h => h.GetProperty("id").GetGuid()).ToArray());

        HttpResponseMessage missing = await WebTestClient.SendJsonAsync(web, HttpMethod.Put, $"/api/sources/{Guid.NewGuid()}", new { title = "Nothing", holdings = Array.Empty<object>() }, ct);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task Saving_a_source_sets_changes_and_clears_each_holding_s_url()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User user, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        Guid id = await WebTestClient.CreateAsync(
            web,
            "/api/sources",
            new
            {
                title = "Loon. Baptisms",
                holdings = new[]
                {
                    new { repositoryName = "A", note = (string?)"film 1", url = (string?)"https://example.org/a" },
                    new { repositoryName = "B", note = (string?)null, url = (string?)"https://example.org/b" },
                },
            },
            ct);
        JsonElement[] before = (await WebTestClient.GetOkAsync(web, $"/api/sources/{id}", ct)).GetProperty("holdings").EnumerateArray().ToArray();
        Assert.Equal("https://example.org/a", before[0].GetProperty("untrusted").GetProperty("url").GetString());
        Assert.Equal("https://example.org/b", before[1].GetProperty("untrusted").GetProperty("url").GetString());

        HttpResponseMessage saved = await WebTestClient.SendJsonAsync(
            web,
            HttpMethod.Put,
            $"/api/sources/{id}",
            new
            {
                title = "Loon. Baptisms",
                holdings = new[]
                {
                    new { repositoryName = "A", note = (string?)"film 1", url = (string?)"https://example.org/a2" },
                    new { repositoryName = "B", note = (string?)null, url = (string?)null },
                },
            },
            ct);
        Assert.Equal(HttpStatusCode.NoContent, saved.StatusCode);
        JsonElement[] after = (await WebTestClient.GetOkAsync(web, $"/api/sources/{id}", ct)).GetProperty("holdings").EnumerateArray().ToArray();
        Assert.Equal("https://example.org/a2", after[0].GetProperty("untrusted").GetProperty("url").GetString());
        Assert.Equal("film 1", after[0].GetProperty("untrusted").GetProperty("note").GetString());
        Assert.Equal(before[0].GetProperty("id").GetGuid(), after[0].GetProperty("id").GetGuid());
        Assert.Equal(JsonValueKind.Null, after[1].GetProperty("untrusted").GetProperty("url").ValueKind);
        Assert.Equal(before[1].GetProperty("id").GetGuid(), after[1].GetProperty("id").GetGuid());
    }
}
