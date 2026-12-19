using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Kapwa.Core;
using Kapwa.Core.Model;
using Kapwa.Core.Writes;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Kapwa.Tests;

public class RestSourceTests(PostgresFixture postgres)
{
    private static object Locator(string? locator = null) =>
        new { locator };

    private static async Task<(Guid Id, Guid SourceId)> SaveCitationAsync(HttpClient web, object source, object citation, CancellationToken ct)
    {
        HttpResponseMessage created = await WebTestClient.SendJsonAsync(web, HttpMethod.Post, "/api/citations", source is Guid sourceId ? new { sourceId, citation } : new { source, citation }, ct);
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        JsonElement body = await created.Content.ReadFromJsonAsync<JsonElement>(ct);
        return (body.GetProperty("citationId").GetGuid(), body.GetProperty("sourceId").GetGuid());
    }

    [Fact]
    public async Task A_source_is_deleted_over_rest_only_when_it_has_no_citation_or_file()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User user) = await TestTokens.MintAsync(factory);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        Task<HttpResponseMessage> DeleteAsync(Guid id) => WebTestClient.SendJsonAsync(web, HttpMethod.Delete, $"/api/sources/{id}", null, ct);

        (_, Guid cited) = await SaveCitationAsync(web, new { title = "Register" }, Locator("no. 1"), ct);
        HttpResponseMessage refused = await DeleteAsync(cited);
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Equal("record_in_use", (await refused.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
        await WebTestClient.GetOkAsync(web, $"/api/sources/{cited}", ct);

        Guid held = await WebTestClient.CreateAsync(
            web, "/api/sources", new { title = "Ledger", holdings = new[] { new { repositoryName = "Parish" } } }, ct);
        Assert.Equal(HttpStatusCode.NoContent, (await DeleteAsync(held)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await web.GetAsync($"/api/sources/{held}", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await DeleteAsync(held)).StatusCode);

        Assert.Equal(HttpStatusCode.NotFound, (await DeleteAsync(Guid.NewGuid())).StatusCode);
    }

    [Fact]
    public async Task A_source_reads_with_its_title_repository_notes_and_only_its_own_citations()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User user) = await TestTokens.MintAsync(factory);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        (Guid firstId, Guid sourceA) = await SaveCitationAsync(
            web,
            new { title = "Maribojoc. Baptisms 1900", holdings = new[] { new { repositoryName = "Diocese of Tagbilaran" } }, notes = "Bound volume" },
            Locator("bk. 1, f. 9v, no. 2"),
            ct);
        (Guid secondId, _) = await SaveCitationAsync(web, sourceA, Locator("no. 2"), ct);
        (Guid otherId, Guid sourceB) = await SaveCitationAsync(web, new { title = "Loon. Burials 1901" }, Locator("no. 1"), ct);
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

        JsonElement[] citations = page.GetProperty("citations").EnumerateArray().ToArray();
        Assert.Equal(
            new[] { firstId, secondId }.Order().ToArray(),
            citations.Select(e => e.GetProperty("citationId").GetGuid()).Order().ToArray());
        Assert.DoesNotContain(otherId, citations.Select(e => e.GetProperty("citationId").GetGuid()));

        JsonElement first = citations.Single(e => e.GetProperty("citationId").GetGuid() == firstId);
        JsonElement text = first.GetProperty("untrusted");
        Assert.Equal("bk. 1, f. 9v, no. 2", text.GetProperty("locator").GetString());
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
        (_, User user) = await TestTokens.MintAsync(factory);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        (Guid citationId, Guid sourceId) = await SaveCitationAsync(
            web,
            new { title = "Maribojoc. Baptisms 1900", holdings = new[] { new { repositoryName = "FamilySearch", note = (string?)"film 1" } } },
            Locator("no. 1"),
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
        }
    }

    [Fact]
    public async Task A_sources_citations_read_in_register_order_however_they_were_added()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User user) = await TestTokens.MintAsync(factory);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        // The register order, as the values to send; a shuffled order of adding follows below.
        (string Key, string? Date, string? Locator)[] register =
        [
            ("e01", "1914-01-05", "f. 10, no. 3"),
            ("e02", "1914-02-01", "5"),
            ("e03", "1914-02-01", "007"),
            ("e04", "1914-02-01", "10"),
            ("e05", "1914-02-01", "10a"),
            ("e06", "1914-02-01", "10B"),
            ("e07", "1914-02-01", "A1"),
            ("e08", "1914-02-01", "bk. 1, f. 9v, no. 2"),
            ("e09", "1914-02-01", "bk. 1, f. 10r, no. 3"),
            ("e10", "1914-02-01", "bk. 1, f. 10r, no. 12"),
            ("e11", "1914-02-01", "bk. 2, f. 1"),
            ("e12", "1914-02-01", "bk. 10, f. 1"),
            ("e13", "1914-02-01", "no. 7"),
            ("e14", "1914-02-01", null),
            ("e15", null, "no. 1"),
            ("e16", null, null),
            ("e17", null, null),
        ];
        int[] addedOrder = [8, 2, 13, 5, 0, 11, 6, 3, 9, 1, 14, 12, 4, 10, 7, 15, 16];

        Guid? sourceId = null;
        Dictionary<string, Guid> ids = [];
        foreach (int index in addedOrder)
        {
            var (key, date, locator) = register[index];
            object citation = new { locator, date };
            (Guid id, Guid source) = await SaveCitationAsync(web, sourceId is { } existing ? existing : new { title = "Register" }, citation, ct);
            sourceId ??= source;
            ids[key] = id;
        }

        JsonElement page = await WebTestClient.GetOkAsync(web, $"/api/sources/{sourceId}", ct);
        Assert.Equal(
            register.Select(r => ids[r.Key]).ToArray(),
            page.GetProperty("citations").EnumerateArray().Select(e => e.GetProperty("citationId").GetGuid()).ToArray());
    }

    [Fact]
    public async Task A_source_s_citations_read_by_record_date_then_place_in_the_source_then_age()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User user) = await TestTokens.MintAsync(factory);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        (Guid c15a, Guid sourceId) = await SaveCitationAsync(web, new { title = "Register" }, new { locator = "no. 9", date = "1915-03-02" }, ct);
        (Guid c14_85, _) = await SaveCitationAsync(web, sourceId, new { locator = "no. 85", date = "1914-11-17" }, ct);
        (Guid c14_9, _) = await SaveCitationAsync(web, sourceId, new { locator = "no. 9", date = "1914-11-17" }, ct);
        (Guid cUndated, _) = await SaveCitationAsync(web, sourceId, new { locator = "no. 1" }, ct);
        (Guid c15b, _) = await SaveCitationAsync(web, sourceId, new { locator = "no. 9", date = "1915-03-02" }, ct);

        JsonElement page = await WebTestClient.GetOkAsync(web, $"/api/sources/{sourceId}", ct);
        Assert.Equal(
            [c14_9, c14_85, c15a, c15b, cUndated],
            page.GetProperty("citations").EnumerateArray().Select(e => e.GetProperty("citationId").GetGuid()).ToArray());

        (Guid c17, _) = await SaveCitationAsync(web, sourceId, new { locator = "no. 2", date = "1917-01-01" }, ct);
        HttpResponseMessage dated = await WebTestClient.SendJsonAsync(web, HttpMethod.Put, $"/api/sources/{sourceId}", new { title = "Register", date = "1916" }, ct);
        Assert.Equal(HttpStatusCode.NoContent, dated.StatusCode);

        JsonElement datedPage = await WebTestClient.GetOkAsync(web, $"/api/sources/{sourceId}", ct);
        Assert.Equal(
            [c14_9, c14_85, c15a, c15b, cUndated, c17],
            datedPage.GetProperty("citations").EnumerateArray().Select(e => e.GetProperty("citationId").GetGuid()).ToArray());
    }

    [Fact]
    public async Task A_source_with_more_than_fifty_citations_reads_them_all()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User user) = await TestTokens.MintAsync(factory);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        Guid? sourceId = null;
        for (int number = 51; number >= 1; number--)
        {
            (_, Guid source) = await SaveCitationAsync(web, sourceId is { } existing ? existing : new { title = "Long register" }, new { locator = number.ToString() }, ct);
            sourceId ??= source;
        }

        JsonElement page = await WebTestClient.GetOkAsync(web, $"/api/sources/{sourceId}", ct);
        Assert.Equal(
            Enumerable.Range(1, 51).Select(n => n.ToString()).ToArray(),
            page.GetProperty("citations").EnumerateArray().Select(e => e.GetProperty("untrusted").GetProperty("locator").GetString()!).ToArray());
    }

    [Fact]
    public async Task A_source_is_retitled_on_every_citation_under_it_and_keeps_its_repository()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User user) = await TestTokens.MintAsync(factory);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        (Guid firstId, Guid sourceId) = await SaveCitationAsync(web, new { title = "Loon. Baptisms 1900", holdings = new[] { new { repositoryName = "FamilySearch" } } }, Locator("no. 1"), ct);
        (Guid secondId, _) = await SaveCitationAsync(web, sourceId, Locator("no. 2"), ct);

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
        (_, User user) = await TestTokens.MintAsync(factory);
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
        (_, User user) = await TestTokens.MintAsync(factory);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        Guid id = await WebTestClient.CreateAsync(web, "/api/sources", new { title = "Loon. Census" }, ct);

        HttpResponseMessage saved = await WebTestClient.SendJsonAsync(
            web, HttpMethod.Put, $"/api/sources/{id}", new { title = "Loon. Census", date = "1903" }, ct);
        Assert.Equal(HttpStatusCode.NoContent, saved.StatusCode);
        JsonElement page = await WebTestClient.GetOkAsync(web, $"/api/sources/{id}", ct);
        Assert.Equal("1903", page.GetProperty("date").GetProperty("normalized").GetString());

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
        (_, User user) = await TestTokens.MintAsync(factory);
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
    public async Task Updating_a_source_with_201_holdings_keeps_them_all()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User user) = await TestTokens.MintAsync(factory);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        Guid id = await WebTestClient.CreateAsync(web, "/api/sources", new { title = "Loon. Baptisms" }, ct);
        var holdings = Enumerable.Range(0, 201).Select(i => new { repositoryName = $"Archive {i}" }).ToArray();

        HttpResponseMessage saved = await WebTestClient.SendJsonAsync(web, HttpMethod.Put, $"/api/sources/{id}", new { title = "Loon. Baptisms", holdings }, ct);

        Assert.Equal(HttpStatusCode.NoContent, saved.StatusCode);
        JsonElement page = await WebTestClient.GetOkAsync(web, $"/api/sources/{id}", ct);
        Assert.Equal(201, page.GetProperty("holdings").GetArrayLength());
    }

    [Fact]
    public async Task Saving_a_source_sets_changes_and_clears_each_holding_s_url()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User user) = await TestTokens.MintAsync(factory);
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
    [Fact]
    public async Task Saving_a_source_without_a_holding_keeps_its_files_and_takes_the_holding_off_their_lists_in_one_batch()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User user) = await TestTokens.MintAsync(factory);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);
        (Guid sourceId, Guid[] holdings) = await RestMediaTests.CreateSourceAsync(web, ["Archive A", "Archive B", "Archive C"], ct);

        async Task<Guid> UploadAsync(Guid holding, string body)
        {
            HttpResponseMessage response = await WebTestClient.SendBytesAsync(
                web, $"/api/sources/{sourceId}/files?holdingId={holding}", System.Text.Encoding.ASCII.GetBytes(body), "application/octet-stream", true, ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return (await response.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("id").GetGuid();
        }

        Guid a = await UploadAsync(holdings[0], "one");
        Assert.Equal(a, await UploadAsync(holdings[1], "one"));
        Guid b = await UploadAsync(holdings[0], "two");

        async Task<HttpResponseMessage> SaveAsync(params string[] repositories) =>
            await WebTestClient.SendJsonAsync(
                web, HttpMethod.Put, $"/api/sources/{sourceId}", new { title = "Register", holdings = repositories.Select(r => new { repositoryName = r }).ToArray() }, ct);

        // A holding a live citation copy uses is still refused, and nothing changes.
        await using (AsyncServiceScope scope = factory.Services.CreateAsyncScope())
        {
            Actor actor = await TestActors.ForUserAsync(scope.ServiceProvider, user.UserName!, ct);
            await TestWrites.RunAsync(
                scope.ServiceProvider,
                actor,
                async (writes, token) =>
                {
                    Guid citation = await writes.CreateCitationAsync(sourceId, new CitationValues("no. 1", null, null, null), token);
                    await writes.CreateCitationHoldingAsync(citation, holdings[2], null, null, token);
                },
                ct);
        }

        HttpResponseMessage refused = await SaveAsync("Archive A", "Archive B");
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Equal("holding_in_use", (await refused.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
        await using (AsyncServiceScope scope = factory.Services.CreateAsyncScope())
        {
            KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
            Assert.Equal(3, await db.Holdings.CountAsync(ct));
            Assert.Equal(3, await db.SourceFileHoldings.CountAsync(ct));
        }

        HttpResponseMessage saved = await SaveAsync("Archive B", "Archive C");
        Assert.Equal(HttpStatusCode.NoContent, saved.StatusCode);

        await using (AsyncServiceScope scope = factory.Services.CreateAsyncScope())
        {
            KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
            Assert.Equal(holdings[1..].Order().ToArray(), (await db.Holdings.Where(h => h.SourceId == sourceId).Select(h => h.Id).ToListAsync(ct)).Order().ToArray());
            Assert.NotNull((await db.Holdings.IgnoreQueryFilters().SingleAsync(h => h.Id == holdings[0], ct)).DeletedAt);
            Assert.Equal(new[] { a, b }.Order(), (await db.Media.Select(m => m.Id).ToListAsync(ct)).Order());
            Assert.Equal([holdings[1]], await db.SourceFileHoldings.Where(l => l.MediaId == a).Select(l => l.HoldingId).ToArrayAsync(ct));
            Assert.Empty(await db.SourceFileHoldings.Where(l => l.MediaId == b).ToListAsync(ct));

            Guid holdingBatch = (await db.AuditEntries.SingleAsync(e => e.RecordType == "holding" && e.RecordId == holdings[0] && e.OperationType == AuditOperationType.Delete, ct)).BatchId;
            Assert.Equal(
                2,
                await db.AuditEntries.CountAsync(e => e.RecordType == "source_file_holding" && e.OperationType == AuditOperationType.Delete && e.BatchId == holdingBatch, ct));
            Assert.Equal(0, await db.AuditEntries.CountAsync(e => e.RecordType == "media" && e.OperationType == AuditOperationType.Delete, ct));
        }

        // A holding on 201 files is removed the same way.
        (Guid manySource, Guid[] manyHoldings) = await RestMediaTests.CreateSourceAsync(web, ["Archive D"], ct);
        await using (AsyncServiceScope scope = factory.Services.CreateAsyncScope())
        {
            Actor actor = await TestActors.ForUserAsync(scope.ServiceProvider, user.UserName!, ct);
            await TestWrites.RunAsync(
                scope.ServiceProvider,
                actor,
                async (writes, token) =>
                {
                    for (int i = 0; i < 201; i++)
                    {
                        await writes.CreateSourceFileAsync(manySource, manyHoldings[0], "application/pdf", 1, i.ToString("x64"), null, null, token);
                    }
                },
                ct);
        }

        HttpResponseMessage cleared = await WebTestClient.SendJsonAsync(web, HttpMethod.Put, $"/api/sources/{manySource}", new { title = "Register", holdings = Array.Empty<object>() }, ct);
        Assert.Equal(HttpStatusCode.NoContent, cleared.StatusCode);
        await using (AsyncServiceScope scope = factory.Services.CreateAsyncScope())
        {
            KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
            Assert.Equal(201, await db.Media.CountAsync(m => m.SourceId == manySource, ct));
            Assert.False(await db.SourceFileHoldings.AnyAsync(l => l.HoldingId == manyHoldings[0], ct));
            Guid manyBatch = (await db.AuditEntries.SingleAsync(e => e.RecordType == "holding" && e.RecordId == manyHoldings[0] && e.OperationType == AuditOperationType.Delete, ct)).BatchId;
            Assert.Equal(201, await db.AuditEntries.CountAsync(e => e.RecordType == "source_file_holding" && e.OperationType == AuditOperationType.Delete && e.BatchId == manyBatch, ct));
        }
    }

    [Fact]
    public async Task A_holding_is_added_changed_and_removed_on_its_own()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User user) = await TestTokens.MintAsync(factory);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);
        (Guid sourceId, Guid[] holdings) = await RestMediaTests.CreateSourceAsync(web, ["FamilySearch"], ct);

        // Adding names a stored repository or makes a new one, and a repository the source lists already is refused.
        Guid added = await WebTestClient.CreateAsync(
            web, $"/api/sources/{sourceId}/holdings", new { repositoryName = "Maribojoc parish", note = "Original register", url = (string?)null }, ct);
        HttpResponseMessage twice = await WebTestClient.SendJsonAsync(web, HttpMethod.Post, $"/api/sources/{sourceId}/holdings", new { repositoryName = "FamilySearch" }, ct);
        Assert.Equal(HttpStatusCode.BadRequest, twice.StatusCode);
        Assert.Equal("holding_exists", (await twice.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
        HttpResponseMessage blank = await WebTestClient.SendJsonAsync(web, HttpMethod.Post, $"/api/sources/{sourceId}/holdings", new { repositoryName = " " }, ct);
        Assert.Equal(HttpStatusCode.BadRequest, blank.StatusCode);

        JsonElement page = await WebTestClient.GetOkAsync(web, $"/api/sources/{sourceId}", ct);
        Assert.Equal(
            ["FamilySearch", "Maribojoc parish"],
            page.GetProperty("holdings").EnumerateArray().Select(h => h.GetProperty("untrusted").GetProperty("repositoryName").GetString()!).ToArray());
        Assert.Equal(added, page.GetProperty("holdings")[1].GetProperty("id").GetGuid());

        // Changing sets the note and link, and keeps the repository.
        HttpResponseMessage changed = await WebTestClient.SendJsonAsync(
            web, HttpMethod.Put, $"/api/holdings/{holdings[0]}", new { note = "Film 007768845", url = "https://www.familysearch.org/search/catalog/1" }, ct);
        Assert.Equal(HttpStatusCode.NoContent, changed.StatusCode);
        page = await WebTestClient.GetOkAsync(web, $"/api/sources/{sourceId}", ct);
        JsonElement first = page.GetProperty("holdings")[0];
        Assert.Equal(("FamilySearch", "Film 007768845", "https://www.familysearch.org/search/catalog/1"), (
            first.GetProperty("untrusted").GetProperty("repositoryName").GetString(),
            first.GetProperty("untrusted").GetProperty("note").GetString(),
            first.GetProperty("untrusted").GetProperty("url").GetString()));

        // Removing leaves the files, which lose the holding from their lists; a holding a citation's copy names is refused.
        HttpResponseMessage uploaded = await WebTestClient.SendBytesAsync(
            web, $"/api/sources/{sourceId}/files?holdingId={added}", System.Text.Encoding.ASCII.GetBytes("scan"), "application/octet-stream", true, ct);
        Assert.Equal(HttpStatusCode.OK, uploaded.StatusCode);
        await using (AsyncServiceScope scope = factory.Services.CreateAsyncScope())
        {
            Actor actor = await TestActors.ForUserAsync(scope.ServiceProvider, user.UserName!, ct);
            await TestWrites.RunAsync(
                scope.ServiceProvider,
                actor,
                async (writes, token) =>
                {
                    Guid citation = await writes.CreateCitationAsync(sourceId, new CitationValues("no. 1", null, null, null), token);
                    await writes.CreateCitationHoldingAsync(citation, holdings[0], null, null, token);
                },
                ct);
        }

        HttpResponseMessage refused = await WebTestClient.SendJsonAsync(web, HttpMethod.Delete, $"/api/holdings/{holdings[0]}", null, ct);
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Equal("holding_in_use", (await refused.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());

        HttpResponseMessage removed = await WebTestClient.SendJsonAsync(web, HttpMethod.Delete, $"/api/holdings/{added}", null, ct);
        Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
        page = await WebTestClient.GetOkAsync(web, $"/api/sources/{sourceId}", ct);
        Assert.Equal([holdings[0]], page.GetProperty("holdings").EnumerateArray().Select(h => h.GetProperty("id").GetGuid()).ToArray());
        Assert.Single(page.GetProperty("files").EnumerateArray());
        Assert.Empty(page.GetProperty("files")[0].GetProperty("holdingIds").EnumerateArray());

        HttpResponseMessage gone = await WebTestClient.SendJsonAsync(web, HttpMethod.Put, $"/api/holdings/{added}", new { note = "x" }, ct);
        Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);
    }

    [Fact]
    public async Task A_source_lists_its_files_in_the_natural_order_of_their_names()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User user) = await TestTokens.MintAsync(factory);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);
        (Guid sourceId, Guid[] holdings) = await RestMediaTests.CreateSourceAsync(web, ["Archive A", "Archive B"], ct);

        async Task<Guid> UploadAsync(Guid holding, string name, string body)
        {
            HttpResponseMessage response = await WebTestClient.SendBytesAsync(
                web, $"/api/sources/{sourceId}/files?holdingId={holding}&fileName={name}", System.Text.Encoding.ASCII.GetBytes(body), "application/octet-stream", true, ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return (await response.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("id").GetGuid();
        }

        await UploadAsync(holdings[0], "page10.jpg", "ten");
        Guid nine = await UploadAsync(holdings[0], "page9.jpg", "nine!");
        await UploadAsync(holdings[0], "Page2.pdf", "%PDF-two");
        await UploadAsync(holdings[1], "film.zip", "PK\x03\x04zip");

        JsonElement page = await WebTestClient.GetOkAsync(web, $"/api/sources/{sourceId}", ct);
        JsonElement files = page.GetProperty("files");
        Assert.Equal(
            ["film.zip", "Page2.pdf", "page9.jpg", "page10.jpg"],
            files.EnumerateArray().Select(f => f.GetProperty("untrusted").GetProperty("name").GetString()!).ToArray());
        JsonElement pdf = files[1];
        Assert.Equal([holdings[0]], pdf.GetProperty("holdingIds").EnumerateArray().Select(h => h.GetGuid()).ToArray());
        Assert.Equal(JsonValueKind.Null, pdf.GetProperty("citationId").ValueKind);
        Assert.Equal("application/pdf", pdf.GetProperty("contentType").GetString());
        Assert.Equal(8, pdf.GetProperty("byteSize").GetInt64());
        Assert.Equal([holdings[1]], files[0].GetProperty("holdingIds").EnumerateArray().Select(h => h.GetGuid()).ToArray());

        await using (KapwaDbContext db = new TestDatabase(connectionString).CreateDbContext())
        {
            MediaItem row = await db.Media.SingleAsync(m => m.Id == nine, ct);
            row.DeletedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(ct);
        }

        JsonElement after = await WebTestClient.GetOkAsync(web, $"/api/sources/{sourceId}", ct);
        Assert.Equal(
            ["film.zip", "Page2.pdf", "page10.jpg"],
            after.GetProperty("files").EnumerateArray().Select(f => f.GetProperty("untrusted").GetProperty("name").GetString()!).ToArray());
    }
}