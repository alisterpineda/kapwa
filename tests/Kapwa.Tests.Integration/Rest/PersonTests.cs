using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;

using Kapwa.Core;
using Kapwa.Core.Model;
using Kapwa.Core.Services;

using Microsoft.Extensions.DependencyInjection;

using ModelContextProtocol.Client;

using Xunit;

namespace Kapwa.Tests.Integration.Rest;

public class PersonTests(PostgresFixture postgres)
{
    private static readonly string[] Compared = ["id", "facts", "relationships", "namedIn", "siblings", "familyEvents"];

    [Fact]
    public async Task The_person_endpoint_returns_what_get_people_returns_to_any_signed_in_user()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User owner) = await TestTokens.MintAsync(factory);
        (_, User stranger) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        LoadedCitation citation = await TestCitations.LoadBaptismAsync(client, ct);
        Guid childId = citation.Persons["child"];

        // The tool describes each citation once; put back where it is cited or names the person, it says what the endpoint says.
        (JsonElement read, Dictionary<Guid, JsonElement> citations) = await McpTestClient.GetPersonAndCitationsAsync(client, childId, ct);
        JsonElement viaMcp = JsonSerializer.SerializeToElement(WithCitations(JsonNode.Parse(read.GetRawText())!, citations));

        using HttpClient web = await WebTestClient.SignedInAsync(factory, owner.Id);
        HttpResponseMessage response = await web.GetAsync($"/api/persons/{childId}", ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        JsonElement body = await response.Content.ReadFromJsonAsync<JsonElement>(ct);

        foreach (string property in Compared)
        {
            Assert.True(JsonNode.DeepEquals(Strip(JsonNode.Parse(viaMcp.GetProperty(property).GetRawText())), Strip(JsonNode.Parse(body.GetProperty(property).GetRawText()))), property);
        }

        Assert.True(body.TryGetProperty("namedIn", out _));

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
            "add_citation",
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
            "add_citation",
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
    public async Task A_person_read_folds_a_couples_ceremonies_into_one_couple_and_starts_a_new_one_after_a_divorce()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User owner) = await TestTokens.MintAsync(factory);
        Guid wife;
        Guid husband;
        Guid partner;
        Guid civil;
        Guid religious;
        Guid divorce;
        Guid remarriage;
        Guid partnership;
        await using (AsyncServiceScope scope = factory.Services.CreateAsyncScope())
        {
            IServiceProvider services = scope.ServiceProvider;
            Actor actor = new(owner.Id, owner.UserName!, "test");
            TestCreates creates = new(services);
            wife = await TestTrees.AddPersonAsync(services, actor, "Aleja Ramasola", "female", ct);
            husband = await TestTrees.AddPersonAsync(services, actor, "Antonio Alagon", "male", ct);
            partner = await TestTrees.AddPersonAsync(services, actor, "Pedro Santos", "male", ct);

            async Task<Guid> Pair(string type, Guid other, string role, string date, string? value = null) =>
                (await creates.FactAsync(actor, new NewFact(type, [new NewFactParticipant(wife, role), new NewFactParticipant(other, role)], value, date), ct)).FactId;

            await Pair("engagement", husband, "partner", "1913");
            remarriage = await Pair("marriage", husband, "spouse", "1935");
            divorce = await Pair("divorce", husband, "spouse", "1930");
            religious = await Pair("marriage", husband, "spouse", "1915", "religious");
            civil = await Pair("marriage", husband, "spouse", "1914", "civil");
            partnership = await Pair("partnership", partner, "partner", "1940", "common law");
        }

        using HttpClient web = await WebTestClient.SignedInAsync(factory, owner.Id);
        JsonElement[] couples = (await ReadPersonAsync(web, wife, ct)).GetProperty("couples").EnumerateArray().ToArray();

        Assert.Equal([husband, husband, partner], couples.Select(c => c.GetProperty("person").GetProperty("personId").GetGuid()));
        Assert.Equal(["spouse", "spouse", "partner"], couples.Select(c => c.GetProperty("relation").GetString()));
        Assert.Equal(
            [("marriage", "1914", "civil"), ("marriage", "1915", "religious"), ("divorce", "1930", null)],
            Marks(couples[0]));
        Assert.Equal([civil, religious, divorce], couples[0].GetProperty("factIds").EnumerateArray().Select(f => f.GetGuid()));
        Assert.Equal([("marriage", "1935", null)], Marks(couples[1]));
        Assert.Equal([remarriage], couples[1].GetProperty("factIds").EnumerateArray().Select(f => f.GetGuid()));
        Assert.Equal([("partnership", "1940", "common law")], Marks(couples[2]));
        Assert.Equal([partnership], couples[2].GetProperty("factIds").EnumerateArray().Select(f => f.GetGuid()));
        Assert.Equal("Antonio Alagon", couples[0].GetProperty("person").GetProperty("untrusted").GetProperty("nameAsWritten").GetString());
        Assert.Equal("male", couples[0].GetProperty("person").GetProperty("sex").GetString());

        static (string?, string?, string?)[] Marks(JsonElement couple) =>
            [.. couple.GetProperty("marks").EnumerateArray().Select(m => (
                m.GetProperty("type").GetString(),
                m.GetProperty("date").GetProperty("normalized").GetString(),
                m.GetProperty("untrusted").GetProperty("kind").GetString()))];
    }

    [Fact]
    public async Task A_citation_roles_godparent_and_witness_read_as_associations_from_both_sides()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User owner) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        JsonElement baptism = await McpTestClient.CallOkAsync(
            client,
            "add_citation",
            $$$"""
            {
              "source": {"title": "Baptisms 1914"},
              "citation": {"locator": "no. 1", "date": "1914-03-02"},
              "names": [
                {"ref": "child", "nameAsWritten": "Juan Cruz", "person": {"nameAsWritten": "Juan Cruz"}},
                {"ref": "maria", "nameAsWritten": "Maria Cruz", "role": "godparent", "person": {"nameAsWritten": "Maria Cruz"}},
                {"ref": "jose", "nameAsWritten": "José Cabanura", "role": "godparent"},
                {"ref": "pedro", "nameAsWritten": "Pedro Santos", "role": "witness"}
              ],
              "facts": [
                {"type": "baptism", "participants": [{"name": "child", "role": "child"}]},
                {"type": "birth", "participants": [{"name": "child", "role": "child"}]}
              ]
            }
            """,
            ct);
        JsonElement[] names = baptism.GetProperty("names").EnumerateArray().ToArray();
        Guid child = names.Single(n => n.GetProperty("ref").GetString() == "child").GetProperty("personId").GetGuid();
        Guid maria = names.Single(n => n.GetProperty("ref").GetString() == "maria").GetProperty("personId").GetGuid();
        Guid mariaName = names.Single(n => n.GetProperty("ref").GetString() == "maria").GetProperty("id").GetGuid();
        Guid jose = names.Single(n => n.GetProperty("ref").GetString() == "jose").GetProperty("id").GetGuid();
        Guid citation = baptism.GetProperty("citationId").GetGuid();
        JsonElement census = await McpTestClient.CallOkAsync(
            client,
            "add_citation",
            $$$"""
            {
              "source": {"title": "Census 1920"},
              "citation": {"locator": "p. 4"},
              "names": [{"ref": "maria", "nameAsWritten": "Maria Cruz", "role": "godparent", "personId": "{{{maria}}}"}],
              "facts": [{"type": "residence", "participants": [{"name": "maria", "role": "subject"}]}]
            }
            """,
            ct);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, owner.Id);

        JsonElement[] held = (await ReadPersonAsync(web, maria, ct)).GetProperty("associations").EnumerateArray().ToArray();

        Assert.Equal(2, held.Length);
        JsonElement line = held[0];
        Assert.Equal("citation_role", line.GetProperty("kind").GetString());
        Assert.Equal("godparent", line.GetProperty("role").GetString());
        Assert.Equal("held", line.GetProperty("side").GetString());
        Assert.Equal(citation, line.GetProperty("citationId").GetGuid());
        Assert.Equal(mariaName, line.GetProperty("citationNameId").GetGuid());
        Assert.Equal("baptism", line.GetProperty("eventType").GetString());
        Assert.Equal(child, Assert.Single(line.GetProperty("about").EnumerateArray()).GetProperty("personId").GetGuid());
        Assert.StartsWith("1914", line.GetProperty("date").GetProperty("normalized").GetString());
        Assert.Equal("Baptisms 1914", line.GetProperty("untrusted").GetProperty("sourceTitle").GetString());
        Assert.Equal(JsonValueKind.Null, line.GetProperty("untrusted").GetProperty("notes").ValueKind);
        JsonElement other = held[1];
        Assert.Equal(census.GetProperty("citationId").GetGuid(), other.GetProperty("citationId").GetGuid());
        Assert.Equal(JsonValueKind.Null, other.GetProperty("eventType").ValueKind);
        Assert.Empty(other.GetProperty("about").EnumerateArray());
        Assert.Equal("Census 1920", other.GetProperty("untrusted").GetProperty("sourceTitle").GetString());

        JsonElement[] abouts = (await ReadPersonAsync(web, child, ct)).GetProperty("associations").EnumerateArray().ToArray();
        Assert.Equal(["godparent", "witness"], abouts.Select(a => a.GetProperty("role").GetString()));
        JsonElement about = abouts[0];
        Assert.Equal("about", about.GetProperty("side").GetString());
        Assert.Equal("godparent", about.GetProperty("role").GetString());
        Assert.Equal(citation, about.GetProperty("citationId").GetGuid());
        Assert.Equal(JsonValueKind.Null, about.GetProperty("citationNameId").ValueKind);
        Assert.Equal("baptism", about.GetProperty("eventType").GetString());
        JsonElement[] godparents = about.GetProperty("names").EnumerateArray().ToArray();
        Assert.Equal(maria, godparents[0].GetProperty("person").GetProperty("personId").GetGuid());
        Assert.Equal("Maria Cruz", godparents[0].GetProperty("untrusted").GetProperty("nameAsWritten").GetString());
        Assert.Equal(JsonValueKind.Null, godparents[1].GetProperty("person").ValueKind);
        Assert.Equal(jose, godparents[1].GetProperty("citationNameId").GetGuid());
        Assert.Equal("José Cabanura", godparents[1].GetProperty("untrusted").GetProperty("nameAsWritten").GetString());
        JsonElement witness = abouts[1];
        Assert.Equal("about", witness.GetProperty("side").GetString());
        Assert.Equal("Pedro Santos", Assert.Single(witness.GetProperty("names").EnumerateArray()).GetProperty("untrusted").GetProperty("nameAsWritten").GetString());

        // The child is named with no role, so holds no line.
        Assert.DoesNotContain(
            (await ReadPersonAsync(web, child, ct)).GetProperty("associations").EnumerateArray(),
            a => a.GetProperty("side").GetString() == "held");
    }

    [Fact]
    public async Task A_partners_death_is_a_family_event_of_the_person_with_the_relation_partner()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User owner) = await TestTokens.MintAsync(factory);
        Guid person;
        Guid partner;
        Guid death;
        await using (AsyncServiceScope scope = factory.Services.CreateAsyncScope())
        {
            IServiceProvider services = scope.ServiceProvider;
            Actor actor = new(owner.Id, owner.UserName!, "test");
            TestCreates creates = new(services);
            person = await TestTrees.AddPersonAsync(services, actor, "Aleja Ramasola", "female", ct);
            partner = await TestTrees.AddPersonAsync(services, actor, "Pedro Santos", "male", ct);
            await creates.FactAsync(
                actor,
                new NewFact("partnership", [new NewFactParticipant(person, "partner"), new NewFactParticipant(partner, "partner")], "common law", "1920"),
                ct);
            death = (await creates.FactAsync(actor, new NewFact("death", [new NewFactParticipant(partner, "subject")], Date: "1945"), ct)).FactId;
        }

        using HttpClient web = await WebTestClient.SignedInAsync(factory, owner.Id);
        JsonElement familyEvent = Assert.Single((await ReadPersonAsync(web, person, ct)).GetProperty("familyEvents").EnumerateArray());

        Assert.Equal("partner", familyEvent.GetProperty("relation").GetString());
        Assert.Equal(death, familyEvent.GetProperty("factId").GetGuid());
        Assert.Equal(partner, familyEvent.GetProperty("person").GetProperty("personId").GetGuid());
        Assert.Equal("1945", familyEvent.GetProperty("date").GetProperty("normalized").GetString());
    }

    private static JsonNode WithCitations(JsonNode node, Dictionary<Guid, JsonElement> citations)
    {
        foreach (JsonNode child in (node is JsonObject o ? o.Select(p => p.Value) : node is JsonArray a ? a : []).OfType<JsonNode>().ToList())
        {
            WithCitations(child, citations);
        }

        if (node is JsonObject pointer && (pointer.ContainsKey("citationLinkId") || pointer.ContainsKey("citationNameId")) && pointer["citationId"] is { } id)
        {
            bool link = pointer.ContainsKey("citationLinkId");
            JsonObject citation = JsonNode.Parse(citations[id.GetValue<Guid>()].GetRawText())!.AsObject();
            JsonObject text = pointer["untrusted"]?.AsObject() ?? [];
            foreach ((string key, JsonNode? value) in citation["untrusted"]!.AsObject().Where(p => link || p.Key != "names"))
            {
                text[key] = value?.DeepClone();
            }

            foreach ((string key, JsonNode? value) in citation.Where(p => p.Key != "untrusted" && (link || p.Key != "personIds")))
            {
                pointer[key] = value?.DeepClone();
            }

            pointer["untrusted"] = text.DeepClone();
        }

        return node;
    }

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