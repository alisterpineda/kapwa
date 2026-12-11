using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;

using Kapwa.Core.Model;

using ModelContextProtocol.Client;

using Xunit;

namespace Kapwa.Tests;

public class RestPersonTests(PostgresFixture postgres)
{
    private static readonly string[] Compared = ["id", "facts", "relationships", "namedIn", "siblings", "familyEvents"];

    [Fact]
    public async Task The_person_endpoint_returns_what_get_person_returns_to_any_signed_in_user()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User owner) = await TestTokens.MintAsync(factory);
        (_, User stranger) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        LoadedCitation citation = await TestCitations.LoadBaptismAsync(client, ct);
        Guid childId = citation.Persons["child"];

        JsonElement viaMcp = await McpTestClient.CallOkAsync(client, "get_person", $$$"""{"personId": "{{{childId}}}"}""", ct);

        using HttpClient web = await WebTestClient.SignedInAsync(factory, owner.Id);
        HttpResponseMessage response = await web.GetAsync($"/api/persons/{childId}", ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        JsonElement body = await response.Content.ReadFromJsonAsync<JsonElement>(ct);

        foreach (string property in Compared)
        {
            Assert.Equal(WithoutNulls(viaMcp.GetProperty(property)), WithoutNulls(body.GetProperty(property)));
        }

        Assert.True(body.TryGetProperty("namedIn", out _));
        Assert.False(body.TryGetProperty("entries", out _));

        JsonElement baptism = Assert.Single(body.GetProperty("facts").EnumerateArray(), f => f.GetProperty("type").GetString() == "baptism");
        Assert.False(baptism.GetProperty("unsourced").GetBoolean());
        Assert.Contains(baptism.GetProperty("citations").EnumerateArray(), c => c.GetProperty("citationId").GetGuid() == citation.CitationId);

        HttpResponseMessage missing = await web.GetAsync($"/api/persons/{Guid.NewGuid()}", ct);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal("person_not_found", (await missing.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());

        using HttpClient other = await WebTestClient.SignedInAsync(factory, stranger.Id);
        JsonElement fromOther = await WebTestClient.GetOkAsync(other, $"/api/persons/{childId}", ct);
        Assert.Equal(childId, fromOther.GetProperty("id").GetGuid());

        using HttpClient anonymous = WebTestClient.Anonymous(factory);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync($"/api/persons/{childId}", ct)).StatusCode);
    }

    private static async Task<JsonElement> ReadPersonAsync(HttpClient web, Guid personId, CancellationToken ct) =>
        await WebTestClient.GetOkAsync(web, $"/api/persons/{personId}", ct);

    [Fact]
    public async Task A_citation_is_named_by_its_first_cited_event_fact_not_by_an_earlier_state()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User owner) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        JsonElement first = await McpTestClient.CallOkAsync(
            client,
            "add_source_bundle",
            $$$"""
            {
              "source": {"title": "Register A"},
              "citation": {"locator": "no. 1"},
              "names": [
                {"ref": "ana", "nameAsWritten": "Ana", "person": {"nameAsWritten": "Ana"}},
                {"ref": "luis", "nameAsWritten": "Luis", "person": {"nameAsWritten": "Luis"}}
              ],
              "facts": [
                {"type": "residence", "participants": [{"name": "ana", "role": "subject"}]},
                {"type": "marriage", "participants": [{"name": "ana", "role": "spouse"}, {"name": "luis", "role": "spouse"}]},
                {"type": "birth", "participants": [{"name": "ana", "role": "child"}]}
              ]
            }
            """,
            ct);
        Guid ana = first.GetProperty("names").EnumerateArray().Single(n => n.GetProperty("ref").GetString() == "ana").GetProperty("personId").GetGuid();
        await McpTestClient.CallOkAsync(
            client,
            "add_source_bundle",
            $$$"""
            {
              "source": {"title": "Register B"},
              "citation": {"locator": "no. 2"},
              "names": [{"ref": "ana", "nameAsWritten": "Ana", "personId": "{{{ana}}}"}],
              "facts": [{"type": "occupation", "value": "labrador", "participants": [{"name": "ana", "role": "subject"}]}]
            }
            """,
            ct);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, owner.Id);

        JsonElement person = await ReadPersonAsync(web, ana, ct);

        JsonElement[] facts = person.GetProperty("facts").EnumerateArray().ToArray();
        JsonElement residence = Assert.Single(Assert.Single(facts, f => f.GetProperty("type").GetString() == "residence").GetProperty("citations").EnumerateArray());
        Assert.Equal("marriage", residence.GetProperty("recordEvent").GetString());
        JsonElement occupation = Assert.Single(Assert.Single(facts, f => f.GetProperty("type").GetString() == "occupation").GetProperty("citations").EnumerateArray());
        Assert.Equal(JsonValueKind.Null, occupation.GetProperty("recordEvent").ValueKind);
    }

    [Fact]
    public async Task A_person_read_gives_each_cited_and_naming_citation_its_locator()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User owner) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        LoadedCitation baptism = await TestCitations.LoadBaptismAsync(client, ct);
        LoadedCitation marriage = await TestCitations.LoadMarriageAsync(client, ct);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, owner.Id);

        JsonElement groom = await ReadPersonAsync(web, marriage.Persons["groom"], ct);
        JsonElement wedding = Assert.Single(groom.GetProperty("facts").EnumerateArray(), f => f.GetProperty("type").GetString() == "marriage");
        JsonElement link = Assert.Single(wedding.GetProperty("citations").EnumerateArray());
        JsonElement locator = link.GetProperty("locator");
        Assert.Equal("f. 153, no. 85", locator.GetProperty("untrusted").GetProperty("locator").GetString());
        JsonElement marriageCopy = Assert.Single(locator.GetProperty("repositories").EnumerateArray()).GetProperty("untrusted");
        Assert.Equal(
            ("FamilySearch", "film 007768840, image 263", "https://www.familysearch.org/ark:/61903/1:1:X71N-VMRP"),
            (marriageCopy.GetProperty("repositoryName").GetString(), marriageCopy.GetProperty("locator").GetString(), marriageCopy.GetProperty("url").GetString()));

        JsonElement[] namedIn = groom.GetProperty("namedIn").EnumerateArray().ToArray();
        Assert.NotEmpty(namedIn);
        Assert.All(namedIn, n => Assert.NotEqual(JsonValueKind.Null, n.GetProperty("locator").GetProperty("untrusted").ValueKind));
        Assert.Contains(namedIn, n => n.GetProperty("locator").GetProperty("untrusted").GetProperty("locator").GetString() == "f. 153, no. 85");

        JsonElement child = await ReadPersonAsync(web, baptism.Persons["child"], ct);
        JsonElement christening = Assert.Single(child.GetProperty("facts").EnumerateArray(), f => f.GetProperty("type").GetString() == "baptism");
        JsonElement childLocator = Assert.Single(christening.GetProperty("citations").EnumerateArray()).GetProperty("locator");
        Assert.Equal("f. 84, no. 461", childLocator.GetProperty("untrusted").GetProperty("locator").GetString());
        JsonElement childCopy = Assert.Single(childLocator.GetProperty("repositories").EnumerateArray()).GetProperty("untrusted");
        Assert.Equal(
            ("FamilySearch", "film 007768837, image 113", "https://www.familysearch.org/ark:/61903/1:1:66KN-15FR"),
            (childCopy.GetProperty("repositoryName").GetString(), childCopy.GetProperty("locator").GetString(), childCopy.GetProperty("url").GetString()));
    }

    [Fact]
    public async Task A_person_read_gives_each_relative_and_fact_participant_their_preferred_birth_and_death_dates()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User owner) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        LoadedCitation baptism = await TestCitations.LoadBaptismAsync(client, ct);
        LoadedCitation marriage = await TestCitations.LoadMarriageAsync(client, ct);
        Guid child = baptism.Persons["child"];
        Guid bride = marriage.Persons["bride"];
        await McpTestClient.AddFactAsync(client, "birth", "child", child, "1916", ct, order: 1);
        await McpTestClient.AddFactAsync(client, "death", "subject", bride, "1950", ct);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, owner.Id);

        JsonElement groom = await ReadPersonAsync(web, marriage.Persons["groom"], ct);

        JsonElement[] relationships = groom.GetProperty("relationships").EnumerateArray().ToArray();
        JsonElement toChild = Assert.Single(relationships, r => r.GetProperty("otherPerson").GetProperty("personId").GetGuid() == child);
        Assert.Equal("1917-10-09", toChild.GetProperty("otherPerson").GetProperty("life").GetProperty("birth").GetProperty("normalized").GetString());
        JsonElement toFather = Assert.Single(relationships, r => r.GetProperty("otherPerson").GetProperty("personId").GetGuid() == marriage.Persons["groomFather"]);
        Assert.False(toFather.GetProperty("otherPerson").TryGetProperty("life", out JsonElement fatherLife) && fatherLife.ValueKind != JsonValueKind.Null);

        JsonElement wedding = Assert.Single(groom.GetProperty("facts").EnumerateArray(), f => f.GetProperty("type").GetString() == "marriage");
        JsonElement brideParticipant = Assert.Single(wedding.GetProperty("participants").EnumerateArray(), p => p.GetProperty("personId").GetGuid() == bride);
        JsonElement life = brideParticipant.GetProperty("life");
        Assert.Equal("abt 1893", life.GetProperty("birth").GetProperty("normalized").GetString());
        Assert.Equal("1950", life.GetProperty("death").GetProperty("normalized").GetString());
    }

    [Fact]
    public async Task A_person_read_lists_siblings_through_each_shared_parent_and_leaves_out_disproven_ties()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User owner) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid ana = await McpTestClient.CreatePersonAsync(client, "Ana", ct);
        Guid luis = await McpTestClient.CreatePersonAsync(client, "Luis", ct);
        Guid rosa = await McpTestClient.CreatePersonAsync(client, "Rosa", ct);
        Guid ben = await McpTestClient.CreatePersonAsync(client, "Ben", ct);
        Guid carla = await McpTestClient.CreatePersonAsync(client, "Carla", ct);
        Guid dino = await McpTestClient.CreatePersonAsync(client, "Dino", ct);
        Guid marta = await McpTestClient.CreatePersonAsync(client, "Marta", ct);
        Guid eva = await McpTestClient.CreatePersonAsync(client, "Eva", ct);
        await McpTestClient.RelateAsync(client, luis, ana, ct);
        await McpTestClient.RelateAsync(client, rosa, ana, ct);
        await McpTestClient.RelateAsync(client, luis, ben, ct);
        await McpTestClient.RelateAsync(client, rosa, ben, ct);
        await McpTestClient.RelateAsync(client, luis, carla, ct, type: "step");
        await McpTestClient.RelateAsync(client, rosa, dino, ct, status: "disproven");
        await McpTestClient.RelateAsync(client, marta, ana, ct, status: "disproven");
        await McpTestClient.RelateAsync(client, marta, eva, ct);
        await McpTestClient.AddFactAsync(client, "birth", "child", ben, "1898", ct);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, owner.Id);

        JsonElement view = await ReadPersonAsync(web, ana, ct);

        JsonElement[] siblings = view.GetProperty("siblings").EnumerateArray().ToArray();
        Assert.Equal([ben, carla], siblings.Select(s => s.GetProperty("person").GetProperty("personId").GetGuid()));
        static string?[] ThroughNames(JsonElement sibling) => sibling.GetProperty("through").EnumerateArray()
            .Select(t => t.GetProperty("parent").GetProperty("untrusted").GetProperty("nameAsWritten").GetString()).ToArray();
        Assert.Equal(["Luis", "Rosa"], ThroughNames(siblings[0]).Order().ToArray());
        Assert.All(siblings[0].GetProperty("through").EnumerateArray(), t => Assert.Equal("birth", t.GetProperty("relationshipType").GetString()));
        Assert.Equal(["Luis"], ThroughNames(siblings[1]));
        JsonElement carlaTie = Assert.Single(siblings[1].GetProperty("through").EnumerateArray());
        Assert.Equal("step", carlaTie.GetProperty("relationshipType").GetString());
        Assert.Equal("1898", siblings[0].GetProperty("person").GetProperty("life").GetProperty("birth").GetProperty("normalized").GetString());
    }

    [Fact]
    public async Task A_person_read_lists_childrens_births_and_parents_and_spouses_deaths_in_date_order()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User owner) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        LoadedCitation baptism = await TestCitations.LoadBaptismAsync(client, ct);
        LoadedCitation marriage = await TestCitations.LoadMarriageAsync(client, ct);
        Guid bride = marriage.Persons["bride"];
        Guid father = marriage.Persons["groomFather"];
        Guid child = baptism.Persons["child"];
        Guid brideDeath = await McpTestClient.AddFactAsync(client, "death", "subject", bride, "1950", ct);
        Guid fatherDeath = await McpTestClient.AddFactAsync(client, "death", "subject", father, "1930", ct);
        await McpTestClient.AddFactAsync(client, "birth", "child", father, "1870", ct);
        await McpTestClient.AddFactAsync(client, "death", "subject", child, "1990", ct);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, owner.Id);

        JsonElement groom = await ReadPersonAsync(web, marriage.Persons["groom"], ct);

        JsonElement[] events = groom.GetProperty("familyEvents").EnumerateArray().ToArray();
        JsonElement childBirth = Assert.Single(
            (await ReadPersonAsync(web, child, ct)).GetProperty("facts").EnumerateArray(), f => f.GetProperty("type").GetString() == "birth");
        Assert.Equal(
            [("child", "birth", childBirth.GetProperty("id").GetGuid(), "1917-10-09"), ("parent", "death", fatherDeath, "1930"), ("spouse", "death", brideDeath, "1950")],
            events.Select(e => (e.GetProperty("relation").GetString()!, e.GetProperty("type").GetString()!, e.GetProperty("factId").GetGuid(), e.GetProperty("date").GetProperty("normalized").GetString())));
        Assert.Equal([child, father, bride], events.Select(e => e.GetProperty("person").GetProperty("personId").GetGuid()));
        JsonElement spouse = events[2].GetProperty("person");
        Assert.Equal("Aleja Ramasola", spouse.GetProperty("untrusted").GetProperty("nameAsWritten").GetString());
        Assert.Equal("female", spouse.GetProperty("sex").GetString());
    }

    [Fact]
    public async Task A_person_s_photo_choices_are_the_images_on_citations_naming_them()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        Guid person = await WebTestClient.CreateAsync(web, "/api/persons", new { nameAsWritten = "Ana Reyes", sex = "female" }, ct);
        Guid c1 = await TestMedia.LoadCitationAsync(client, ct);
        Guid c2 = await TestMedia.LoadCitationAsync(client, ct);
        Guid c3 = await TestMedia.LoadCitationAsync(client, ct);
        await WebTestClient.CreateAsync(web, $"/api/citations/{c1}/names", new { nameAsWritten = "Ana", personId = person }, ct);
        Guid c2Name = await WebTestClient.CreateAsync(web, $"/api/citations/{c2}/names", new { nameAsWritten = "Ana R.", personId = person }, ct);

        // C2's image is uploaded first, so the list follows the citations' order rather than the images'.
        Guid c2Image = await TestMedia.UploadToCitationAsync(web, c2, TestMedia.Png(48), ct);
        Guid c1First = await TestMedia.UploadToCitationAsync(web, c1, TestMedia.Png(16), ct);
        Guid c1Second = await TestMedia.UploadToCitationAsync(web, c1, TestMedia.Png(32), ct);
        await TestMedia.UploadToCitationAsync(web, c3, TestMedia.Png(64), ct);

        async Task<Guid[]> ChoicesAsync() =>
            (await WebTestClient.GetOkAsync(web, $"/api/persons/{person}/images", ct)).EnumerateArray().Select(m => m.GetProperty("mediaId").GetGuid()).ToArray();

        Assert.Equal([c1First, c1Second, c2Image], await ChoicesAsync());

        Assert.Equal(HttpStatusCode.NoContent, (await WebTestClient.SendJsonAsync(web, HttpMethod.Delete, $"/api/citation-names/{c2Name}/person", null, ct)).StatusCode);
        Assert.Equal([c1First, c1Second], await ChoicesAsync());

        HttpResponseMessage unknown = await web.GetAsync($"/api/persons/{Guid.NewGuid()}/images", ct);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal("person_not_found", (await unknown.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
    }

    private static string WithoutNulls(JsonElement element) => Strip(JsonNode.Parse(element.GetRawText())).ToJsonString();

    private static JsonNode Strip(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject obj:
                JsonObject result = [];
                foreach ((string key, JsonNode? value) in obj)
                {
                    if (value is not null)
                    {
                        result[key] = Strip(value);
                    }
                }

                return result;
            case JsonArray array:
                JsonArray items = [];
                foreach (JsonNode? item in array)
                {
                    items.Add(item is null ? null : Strip(item));
                }

                return items;
            default:
                return node!.DeepClone();
        }
    }
}