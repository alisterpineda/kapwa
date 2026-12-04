using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;

using Kapwa.Core;
using Kapwa.Core.Model;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using ModelContextProtocol.Client;

using Xunit;

namespace Kapwa.Tests;

public class BundleReloadAfterEditTests(PostgresFixture postgres)
{
    // The marriage citation loaded over MCP, and a signed-in browser session that edits it by hand.
    private sealed class Arranged : IAsyncDisposable
    {
        private readonly KapwaApiFactory factory;
        private readonly McpClient client;
        private readonly HttpClient web;

        private Arranged(KapwaApiFactory factory, McpClient client, HttpClient web, LoadedCitation citation, TestDb db)
        {
            this.factory = factory;
            this.client = client;
            this.web = web;
            Citation = citation;
            Db = db;
        }

        public LoadedCitation Citation { get; }

        public TestDb Db { get; }

        public McpClient Client => client;

        public static async Task<Arranged> LoadMarriageAsync(PostgresFixture postgres, CancellationToken ct)
        {
            string connectionString = await postgres.CreateEmptyDatabaseAsync();
            KapwaApiFactory factory = new(connectionString);
            (string token, User user, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
            McpClient client = await McpTestClient.ConnectAsync(factory, token);
            LoadedCitation citation = await TestCitations.LoadMarriageAsync(client, ct);
            HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);
            return new Arranged(factory, client, web, citation, new TestDb(connectionString));
        }

        // A copy of the bundle that loaded the citation, to change before loading again.
        public JsonObject Request() => JsonNode.Parse(Citation.Request!.ToJsonString())!.AsObject();

        public Guid NameId(string reference) => Citation.Names[reference];

        public Guid FactId(int position) => Items("facts")[position].GetProperty("factId").GetGuid();

        public Guid FactLinkId(int position) => Items("facts")[position].GetProperty("citationLinkId").GetGuid();

        public Guid RelationshipLinkId(int position) => Items("relationships")[position].GetProperty("citationLinkId").GetGuid();

        public Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, object? body = null) =>
            WebTestClient.SendJsonAsync(web, method, url, body, TestContext.Current.CancellationToken);

        public async Task SendOkAsync(HttpMethod method, string url, object? body = null) =>
            Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(method, url, body)).StatusCode);

        public Task<JsonElement> GetAsync(string url) => WebTestClient.GetOkAsync(web, url, TestContext.Current.CancellationToken);

        public Task<JsonElement> CitationAsync() => GetAsync($"/api/citations/{Citation.CitationId}");

        public Task<JsonElement> ReloadAsync(JsonObject request) =>
            McpTestClient.CallOkAsync(client, "add_source_bundle", request.ToJsonString(), TestContext.Current.CancellationToken);

        public async Task<T> ReadAsync<T>(Func<KapwaDbContext, Task<T>> read)
        {
            using IServiceScope scope = factory.Services.CreateScope();
            return await read(scope.ServiceProvider.GetRequiredService<KapwaDbContext>());
        }

        public async Task<JsonElement> FactOfPersonAsync(string reference, Guid factId) =>
            (await GetAsync($"/api/persons/{Citation.Persons[reference]}")).GetProperty("facts").EnumerateArray()
                .Single(f => f.GetProperty("id").GetGuid() == factId);

        public async Task<JsonElement> CiteAsync(Guid citationLinkId) =>
            (await CitationAsync()).GetProperty("cites").EnumerateArray().Single(c => c.GetProperty("citationLinkId").GetGuid() == citationLinkId);

        public async ValueTask DisposeAsync()
        {
            web.Dispose();
            await client.DisposeAsync();
            await factory.DisposeAsync();
        }

        private JsonElement[] Items(string property) => Citation.Bundle.GetProperty(property).EnumerateArray().ToArray();
    }

    private static (string RecordType, Guid Id, string Reason)[] Skipped(JsonElement result) =>
        result.GetProperty("skipped").EnumerateArray()
            .Select(s => (s.GetProperty("recordType").GetString()!, s.GetProperty("id").GetGuid(), s.GetProperty("reason").GetString()!))
            .Order()
            .ToArray();

    private static object FactWithDate(string date) => new
    {
        value = (string?)null,
        dateAsWritten = date,
        date,
        placeAsWritten = "natural y vecino de este pueblo",
        placeId = (Guid?)null,
    };

    [Fact]
    public async Task A_reload_leaves_a_hand_edited_row_alone_and_updates_its_neighbours()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using Arranged citation = await Arranged.LoadMarriageAsync(postgres, ct);
        Guid groomResidence = citation.FactId(7);
        await citation.SendOkAsync(HttpMethod.Put, $"/api/facts/{groomResidence}", FactWithDate("18 Nov 1914"));

        JsonObject request = citation.Request();
        request["facts"]![7]!["date"] = "1914-11-20";
        request["facts"]![8]!["date"] = "1914-11-19";
        JsonElement again = await citation.ReloadAsync(request);

        Assert.Equal([("fact", groomResidence, "edited_by_hand")], Skipped(again));
        JsonElement groom = await citation.FactOfPersonAsync("groom", groomResidence);
        Assert.Equal("1914-11-18", groom.GetProperty("date").GetProperty("sortDate").GetString());
        JsonElement bride = await citation.FactOfPersonAsync("bride", citation.FactId(8));
        Assert.Equal("1914-11-19", bride.GetProperty("date").GetProperty("sortDate").GetString());
    }

    [Fact]
    public async Task A_reload_does_not_bring_back_what_was_removed_by_hand()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using Arranged citation = await Arranged.LoadMarriageAsync(postgres, ct);
        Guid witness = citation.NameId("witness1");
        Guid marriage = citation.FactId(0);
        Guid marriageLink = citation.FactLinkId(0);
        await citation.SendOkAsync(HttpMethod.Delete, $"/api/citation-names/{witness}");
        await citation.SendOkAsync(HttpMethod.Delete, $"/api/facts/{marriage}");
        long[] before = await citation.Db.CountRecordRowsAsync(ct, withAudit: true);

        JsonElement again = await citation.ReloadAsync(citation.Request());

        Assert.Equal(before, await citation.Db.CountRecordRowsAsync(ct, withAudit: true));
        Assert.Null(TestCitations.BatchId(again));
        Assert.Equal(8, (await citation.CitationAsync()).GetProperty("names").GetArrayLength());
        Assert.Equal(8, again.GetProperty("names").GetArrayLength());
        Assert.DoesNotContain(again.GetProperty("facts").EnumerateArray(), f => f.GetProperty("factId").GetGuid() == marriage);
        foreach (string spouse in new[] { "groom", "bride" })
        {
            JsonElement person = await citation.GetAsync($"/api/persons/{citation.Citation.Persons[spouse]}");
            Assert.DoesNotContain(person.GetProperty("facts").EnumerateArray(), f => f.GetProperty("type").GetString() == "marriage");
        }

        Assert.Equal(
            new[] { ("citation_link", marriageLink, "deleted_by_hand"), ("citation_name", witness, "deleted_by_hand") }.Order(),
            Skipped(again));
    }

    [Fact]
    public async Task A_reload_does_not_relink_a_name_unlinked_by_hand()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using Arranged citation = await Arranged.LoadMarriageAsync(postgres, ct);
        Guid agustin = citation.NameId("groomFather");
        await citation.SendOkAsync(HttpMethod.Delete, $"/api/citation-names/{agustin}/person");
        long[] before = await citation.Db.CountRecordRowsAsync(ct, withAudit: true);

        JsonElement again = await citation.ReloadAsync(citation.Request());

        Assert.Equal(before, await citation.Db.CountRecordRowsAsync(ct, withAudit: true));
        JsonElement name = (await citation.CitationAsync()).GetProperty("names").EnumerateArray().Single(n => n.GetProperty("id").GetGuid() == agustin);
        Assert.Equal(JsonValueKind.Null, name.GetProperty("person").ValueKind);
        Assert.Contains(("citation_name", agustin, "edited_by_hand"), Skipped(again));
    }

    [Fact]
    public async Task A_reload_does_not_make_a_person_deleted_by_hand_again()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using Arranged citation = await Arranged.LoadMarriageAsync(postgres, ct);
        await citation.SendOkAsync(HttpMethod.Delete, $"/api/persons/{citation.Citation.Persons["groom"]}");
        long[] before = await citation.Db.CountRecordRowsAsync(ct, withAudit: true);

        JsonElement again = await citation.ReloadAsync(citation.Request());

        Assert.Equal(before, await citation.Db.CountRecordRowsAsync(ct, withAudit: true));
        Assert.Null(TestCitations.BatchId(again));
        Assert.Equal(0, await citation.Db.CountAsync("""SELECT count(*) FROM "ExternalIds" WHERE "Value" = 'PJJW-YBJ' AND "DeletedAt" IS NULL""", ct));
        Assert.Equal(0, await citation.Db.CountAsync(
            """SELECT count(*) FROM "Persons" p JOIN "PersonNames" n ON n."PersonId" = p."Id" WHERE p."DeletedAt" IS NULL AND n."NameAsWritten" = 'Antonio Alagon'""", ct));
    }

    [Fact]
    public async Task A_reload_keeps_a_hand_edited_citation_and_quote()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using Arranged citation = await Arranged.LoadMarriageAsync(postgres, ct);
        Guid brideResidenceLink = citation.FactLinkId(8);
        Guid groomResidenceLink = citation.FactLinkId(7);
        await citation.SendOkAsync(HttpMethod.Put, $"/api/citations/{citation.Citation.CitationId}", new
        {
            citation = new
            {
                folio = "153",
                entryNumber = "85",
                film = "007768840",
                imageNumber = "263",
                url = "https://www.familysearch.org/ark:/61903/3:1:3Q9M-CSMZ-T9K3-C",
                accessDate = "2026-12-01",
                notes = "Checked by hand.",
            },
        });
        await citation.SendOkAsync(HttpMethod.Put, $"/api/citation-links/{brideResidenceLink}", new { quote = "quoted by hand", note = (string?)null });

        JsonObject request = citation.Request();
        request["citation"]!["notes"] = "Changed in the bundle.";
        request["facts"]![8]!["quote"] = "changed in the bundle";
        request["facts"]![7]!["quote"] = "also changed in the bundle";
        JsonElement again = await citation.ReloadAsync(request);

        Assert.Equal(
            new[] { ("citation", citation.Citation.CitationId, "edited_by_hand"), ("citation_link", brideResidenceLink, "edited_by_hand") }.Order(),
            Skipped(again));
        Assert.Equal("Checked by hand.", (await citation.CitationAsync()).GetProperty("untrusted").GetProperty("notes").GetString());
        Assert.Equal("quoted by hand", (await citation.CiteAsync(brideResidenceLink)).GetProperty("untrusted").GetProperty("quote").GetString());
        Assert.Equal("also changed in the bundle", (await citation.CiteAsync(groomResidenceLink)).GetProperty("untrusted").GetProperty("quote").GetString());
    }

    [Fact]
    public async Task A_reload_still_updates_rows_the_loader_last_wrote()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using Arranged citation = await Arranged.LoadMarriageAsync(postgres, ct);
        Guid groomResidence = citation.FactId(7);
        await citation.SendOkAsync(HttpMethod.Put, $"/api/facts/{groomResidence}", FactWithDate("18 Nov 1914"));

        JsonObject request = citation.Request();
        request["facts"]![6]!["quote"] = "soltera, de edad";
        JsonElement again = await citation.ReloadAsync(request);

        Assert.Equal([("fact", groomResidence, "edited_by_hand")], Skipped(again));
        Assert.Equal("soltera, de edad", (await citation.CiteAsync(citation.FactLinkId(6))).GetProperty("untrusted").GetProperty("quote").GetString());
    }

    [Fact]
    public async Task A_reload_skips_an_item_that_points_at_a_skipped_one_and_keeps_later_positions()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using Arranged citation = await Arranged.LoadMarriageAsync(postgres, ct);
        Guid removedLink = citation.FactLinkId(1);
        Guid pointingLink = citation.FactLinkId(2);
        CitationLink pointingBefore = await citation.ReadAsync(db => db.CitationLinks.AsNoTracking().SingleAsync(l => l.Id == pointingLink, ct));
        await citation.SendOkAsync(HttpMethod.Delete, $"/api/citation-links/{removedLink}");
        long links = await citation.Db.CountAsync("""SELECT count(*) FROM "CitationLinks" """, ct);

        JsonObject request = citation.Request();
        request["facts"]![13]!["quote"] = "Cura Párroco, cura de este pueblo";
        JsonElement again = await citation.ReloadAsync(request);

        Assert.Equal([("citation_link", removedLink, "deleted_by_hand")], Skipped(again));
        Assert.Equal(links, await citation.Db.CountAsync("""SELECT count(*) FROM "CitationLinks" """, ct));
        CitationLink removed = await citation.ReadAsync(db => db.CitationLinks.IgnoreQueryFilters([QueryFilterNames.SoftDelete]).AsNoTracking().SingleAsync(l => l.Id == removedLink, ct));
        Assert.NotNull(removed.DeletedAt);
        CitationLink pointingAfter = await citation.ReadAsync(db => db.CitationLinks.AsNoTracking().SingleAsync(l => l.Id == pointingLink, ct));
        Assert.Equal(pointingBefore.Version, pointingAfter.Version);
        Assert.Equal(pointingBefore.Quote, pointingAfter.Quote);
        Assert.Equal(pointingBefore.Position, pointingAfter.Position);
        CitationLink last = await citation.ReadAsync(db => db.CitationLinks.AsNoTracking().SingleAsync(l => l.Id == citation.FactLinkId(13), ct));
        Assert.Equal("Cura Párroco, cura de este pueblo", last.Quote);
        Assert.Equal(13, last.Position);
    }

    [Fact]
    public async Task A_reload_leaves_a_hand_made_name_at_a_position_the_bundle_grows_into()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using Arranged citation = await Arranged.LoadMarriageAsync(postgres, ct);
        HttpResponseMessage added = await citation.SendAsync(HttpMethod.Post, $"/api/citations/{citation.Citation.CitationId}/names", new { nameAsWritten = "Hand Made" });
        Assert.Equal(HttpStatusCode.OK, added.StatusCode);
        Guid handMade = (await added.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("id").GetGuid();
        long facts = await citation.Db.CountAsync("""SELECT count(*) FROM "Facts" """, ct);

        JsonObject request = citation.Request();
        request["names"]!.AsArray().Add(new JsonObject { ["ref"] = "extra", ["nameAsWritten"] = "Maria Extra" });
        request["facts"]!.AsArray().Add(new JsonObject
        {
            ["type"] = "residence",
            ["participants"] = new JsonArray(new JsonObject { ["name"] = "extra", ["role"] = "subject" }),
            ["date"] = "1914-11-17",
        });
        JsonElement again = await citation.ReloadAsync(request);

        JsonElement name = (await citation.CitationAsync()).GetProperty("names").EnumerateArray().Single(n => n.GetProperty("id").GetGuid() == handMade);
        Assert.Equal("Hand Made", name.GetProperty("untrusted").GetProperty("nameAsWritten").GetString());
        Assert.Equal(9, name.GetProperty("position").GetInt32());
        Assert.Equal(facts, await citation.Db.CountAsync("""SELECT count(*) FROM "Facts" """, ct));
        Assert.Equal([("citation_name", handMade, "edited_by_hand")], Skipped(again));
        JsonElement[] names = again.GetProperty("names").EnumerateArray().ToArray();
        Assert.Equal(9, names.Length);
        Assert.DoesNotContain(names, n => n.GetProperty("id").GetGuid() == handMade);
    }

    [Fact]
    public async Task A_reload_leaves_a_hand_made_name_alone_after_it_was_linked_over_mcp()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using Arranged citation = await Arranged.LoadMarriageAsync(postgres, ct);
        HttpResponseMessage added = await citation.SendAsync(HttpMethod.Post, $"/api/citations/{citation.Citation.CitationId}/names", new { nameAsWritten = "Hand Made" });
        Assert.Equal(HttpStatusCode.OK, added.StatusCode);
        Guid handMade = (await added.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("id").GetGuid();
        Guid bride = citation.Citation.Persons["bride"];
        await McpTestClient.CallOkAsync(
            citation.Client,
            "link_citation_names",
            new JsonObject { ["links"] = new JsonArray(new JsonObject { ["citationNameId"] = handMade, ["personId"] = bride }) }.ToJsonString(),
            ct);
        long facts = await citation.Db.CountAsync("""SELECT count(*) FROM "Facts" """, ct);

        JsonObject request = citation.Request();
        request["names"]!.AsArray().Add(new JsonObject { ["ref"] = "extra", ["nameAsWritten"] = "Maria Extra" });
        request["facts"]!.AsArray().Add(new JsonObject
        {
            ["type"] = "residence",
            ["participants"] = new JsonArray(new JsonObject { ["name"] = "extra", ["role"] = "subject" }),
            ["date"] = "1914-11-17",
        });
        JsonElement again = await citation.ReloadAsync(request);

        JsonElement name = (await citation.CitationAsync()).GetProperty("names").EnumerateArray().Single(n => n.GetProperty("id").GetGuid() == handMade);
        Assert.Equal("Hand Made", name.GetProperty("untrusted").GetProperty("nameAsWritten").GetString());
        Assert.Equal(facts, await citation.Db.CountAsync("""SELECT count(*) FROM "Facts" """, ct));
        Assert.Equal([("citation_name", handMade, "edited_by_hand")], Skipped(again));
        Assert.DoesNotContain(again.GetProperty("names").EnumerateArray(), n => n.GetProperty("id").GetGuid() == handMade);
    }

    [Fact]
    public async Task A_reload_skips_what_the_citation_says_about_a_name_linked_by_hand_to_someone_else()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using Arranged citation = await Arranged.LoadMarriageAsync(postgres, ct);
        Guid groom = citation.NameId("groom");
        await citation.SendOkAsync(HttpMethod.Delete, $"/api/citation-names/{groom}/person");
        HttpResponseMessage linked = await citation.SendAsync(
            HttpMethod.Put, $"/api/citation-names/{groom}/person", new { person = new { nameAsWritten = "Antonio Otro" } });
        Assert.Equal(HttpStatusCode.OK, linked.StatusCode);
        Guid other = (await linked.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("personId").GetGuid();
        long[] before = await citation.Db.CountRecordRowsAsync(ct, withAudit: true);

        JsonElement again = await citation.ReloadAsync(citation.Request());

        Assert.Equal(before, await citation.Db.CountRecordRowsAsync(ct, withAudit: true));
        Assert.Equal([("citation_name", groom, "edited_by_hand")], Skipped(again));
        JsonElement name = (await citation.CitationAsync()).GetProperty("names").EnumerateArray().Single(n => n.GetProperty("id").GetGuid() == groom);
        Assert.Equal(other, name.GetProperty("person").GetProperty("personId").GetGuid());
        Assert.Empty((await citation.GetAsync($"/api/persons/{other}")).GetProperty("facts").EnumerateArray());
    }

    [Fact]
    public async Task A_source_saved_in_the_browser_keeps_its_holdings_when_its_bundle_loads_again()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using Arranged citation = await Arranged.LoadMarriageAsync(postgres, ct);
        Guid sourceId = citation.Citation.Bundle.GetProperty("sourceId").GetGuid();
        JsonObject request = citation.Request();
        string title = request["source"]!["title"]!.GetValue<string>();
        string notes = request["source"]!["notes"]!.GetValue<string>();
        request["source"]!["holdings"] = new JsonArray(new JsonObject { ["repositoryName"] = "Parish A" });
        await citation.ReloadAsync(request);
        await citation.SendOkAsync(HttpMethod.Put, $"/api/sources/{sourceId}", new { title, notes });
        long repositories = await citation.Db.CountAsync("""SELECT count(*) FROM "Repositories" """, ct);
        long[] before = await citation.Db.CountRecordRowsAsync(ct, withAudit: true);

        request["source"]!["holdings"] = new JsonArray(
            new JsonObject { ["repositoryName"] = "Parish A", ["note"] = "a new note" },
            new JsonObject { ["repositoryName"] = "Parish B" });
        JsonElement again = await citation.ReloadAsync(request);

        Assert.Equal([("source", sourceId, "edited_by_hand")], Skipped(again));
        Assert.Equal(before, await citation.Db.CountRecordRowsAsync(ct, withAudit: true));
        Assert.Equal(repositories, await citation.Db.CountAsync("""SELECT count(*) FROM "Repositories" """, ct));
        Assert.Equal(0, await citation.Db.CountAsync("""SELECT count(*) FROM "Repositories" WHERE "Name" = 'Parish B' """, ct));
        JsonElement[] holdings = (await citation.GetAsync($"/api/sources/{sourceId}")).GetProperty("holdings").EnumerateArray().ToArray();
        Assert.Equal(["FamilySearch", "Parish A"], holdings.Select(h => h.GetProperty("untrusted").GetProperty("repositoryName").GetString()).ToArray());
        Assert.All(holdings, h => Assert.Equal(JsonValueKind.Null, h.GetProperty("untrusted").GetProperty("note").ValueKind));
    }

    [Fact]
    public async Task The_first_load_of_another_citation_leaves_a_hand_edited_source_alone()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using Arranged citation = await Arranged.LoadMarriageAsync(postgres, ct);
        Guid sourceId = citation.Citation.Bundle.GetProperty("sourceId").GetGuid();
        string title = citation.Citation.Request!["source"]!["title"]!.GetValue<string>();
        await citation.SendOkAsync(HttpMethod.Put, $"/api/sources/{sourceId}", new { title, notes = "Edited in the browser." });
        long repositories = await citation.Db.CountAsync("""SELECT count(*) FROM "Repositories" """, ct);

        JsonObject baptism = await TestCitations.PrepareBaptismAsync(citation.Client, ct);
        baptism["source"] = new JsonObject { ["title"] = title, ["notes"] = "Notes from the bundle.", ["holdings"] = new JsonArray(new JsonObject { ["repositoryName"] = "Another archive" }) };
        JsonElement loaded = await citation.ReloadAsync(baptism);

        Assert.True(loaded.GetProperty("created").GetBoolean());
        Assert.Equal(sourceId, loaded.GetProperty("sourceId").GetGuid());
        Assert.Equal([("source", sourceId, "edited_by_hand")], Skipped(loaded));
        Assert.Equal(repositories, await citation.Db.CountAsync("""SELECT count(*) FROM "Repositories" """, ct));
        JsonElement read = await citation.GetAsync($"/api/citations/{loaded.GetProperty("citationId").GetGuid()}");
        Assert.Equal(sourceId, read.GetProperty("source").GetProperty("id").GetGuid());
        Assert.Equal("Edited in the browser.", read.GetProperty("source").GetProperty("untrusted").GetProperty("notes").GetString());
    }

    [Fact]
    public async Task A_reload_finds_its_citation_by_external_id_after_the_source_was_retitled_by_hand()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using Arranged citation = await Arranged.LoadMarriageAsync(postgres, ct);
        Guid sourceId = citation.Citation.Bundle.GetProperty("sourceId").GetGuid();
        string notes = citation.Citation.Request!["source"]!["notes"]!.GetValue<string>();
        await citation.SendOkAsync(HttpMethod.Put, $"/api/sources/{sourceId}", new { title = "Retitled in the browser", notes });
        long sources = await citation.Db.CountAsync("""SELECT count(*) FROM "Sources" """, ct);
        long citations = await citation.Db.CountAsync("""SELECT count(*) FROM "Citations" """, ct);

        JsonElement again = await citation.ReloadAsync(citation.Request());

        Assert.False(again.GetProperty("created").GetBoolean());
        Assert.Equal(citation.Citation.CitationId, again.GetProperty("citationId").GetGuid());
        Assert.Equal(sourceId, again.GetProperty("sourceId").GetGuid());
        Assert.Equal(sources, await citation.Db.CountAsync("""SELECT count(*) FROM "Sources" """, ct));
        Assert.Equal(citations, await citation.Db.CountAsync("""SELECT count(*) FROM "Citations" """, ct));
        Assert.Equal("Retitled in the browser", (await citation.CitationAsync()).GetProperty("source").GetProperty("untrusted").GetProperty("title").GetString());
    }
}
