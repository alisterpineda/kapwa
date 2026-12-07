using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Kapwa.Core.Model;

using ModelContextProtocol.Client;

using Xunit;

namespace Kapwa.Tests;

public class RestCitationFactTests(PostgresFixture postgres)
{
    [Fact]
    public async Task A_citation_entered_by_hand_states_facts_and_relationships_and_reuses_what_the_tree_holds()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, object? body) => WebTestClient.SendJsonAsync(web, method, url, body, ct);
        async Task<JsonElement> BodyAsync(HttpResponseMessage response) => await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        Task<JsonElement> PersonAsync(Guid id) => WebTestClient.GetOkAsync(web, $"/api/persons/{id}", ct);
        async Task<Guid> OkIdAsync(HttpResponseMessage response, string property = "id")
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return (await BodyAsync(response)).GetProperty(property).GetGuid();
        }

        async Task AssertRefusedAsync(HttpResponseMessage response, string? code = null)
        {
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            if (code is not null)
            {
                Assert.Equal(code, (await BodyAsync(response)).GetProperty("code").GetString());
            }
        }

        static JsonElement[] FactsOfType(JsonElement person, string type) =>
            person.GetProperty("facts").EnumerateArray().Where(f => f.GetProperty("type").GetString() == type).ToArray();

        Guid citationId = await OkIdAsync(await SendAsync(HttpMethod.Post, "/api/citations", new
        {
            source = new { title = "Loon. Baptisms 1917" },
            citation = new { entryNumber = "3", film = "007", imageNumber = "12" },
        }), "citationId");

        Guid child = await McpTestClient.CreatePersonAsync(client, "Vicente Pantillana", ct);
        Guid father = await McpTestClient.CreatePersonAsync(client, "Antonio Pantillana", ct);
        Guid mother = await McpTestClient.CreatePersonAsync(client, "Josefa Cruz", ct);
        foreach ((string name, Guid person) in new[] { ("Vicente", child), ("Antonio", father), ("Josefa", mother) })
        {
            Guid citationName = await OkIdAsync(await SendAsync(HttpMethod.Post, $"/api/citations/{citationId}/names", new { nameAsWritten = name }));
            Assert.Equal(HttpStatusCode.OK, (await SendAsync(HttpMethod.Put, $"/api/citation-names/{citationName}/person", new { personId = person })).StatusCode);
        }

        // The father already holds an unsourced birth and an unsourced parent relationship to the child.
        JsonElement birth = await McpTestClient.CallOkAsync(client, "create_conclusion", $$$"""
            {"kind": "fact", "fact": {"type": "birth", "dateAsWritten": "abt 1891", "participants": [{"personId": "{{{father}}}", "role": "child"}]}}
            """, ct);
        Guid birthId = birth.GetProperty("id").GetGuid();
        JsonElement fatherLink = await McpTestClient.CallOkAsync(client, "create_conclusion", $$$"""
            {"kind": "relationship", "relationship": {"parentPersonId": "{{{father}}}", "childPersonId": "{{{child}}}"}}
            """, ct);
        Guid fatherLinkId = fatherLink.GetProperty("id").GetGuid();

        // A new fact is written and cited with the record's words.
        HttpResponseMessage baptism = await SendAsync(HttpMethod.Post, $"/api/citations/{citationId}/facts", new
        {
            fact = new
            {
                type = "baptism",
                participants = new[] { new { personId = child, role = "child" } },
                dateAsWritten = "14 Oct 1917",
                date = "14 Oct 1917",
            },
            quote = "bautizó solemnemente",
        });
        Assert.Equal(HttpStatusCode.OK, baptism.StatusCode);
        JsonElement baptismBody = await BodyAsync(baptism);
        Assert.True(baptismBody.GetProperty("created").GetBoolean());
        Guid baptismId = baptismBody.GetProperty("factId").GetGuid();
        JsonElement onChild = Assert.Single(FactsOfType(await PersonAsync(child), "baptism"));
        Assert.Equal(baptismId, onChild.GetProperty("id").GetGuid());
        Assert.False(onChild.GetProperty("unsourced").GetBoolean());
        JsonElement cited = Assert.Single(onChild.GetProperty("citations").EnumerateArray());
        Assert.Equal(citationId, cited.GetProperty("citationId").GetGuid());
        Assert.Equal("bautizó solemnemente", cited.GetProperty("untrusted").GetProperty("quote").GetString());
        Assert.Equal(baptismBody.GetProperty("citationLinkId").GetGuid(), cited.GetProperty("citationLinkId").GetGuid());
        JsonElement onCitation = await WebTestClient.GetOkAsync(web, $"/api/citations/{citationId}", ct);
        Assert.Contains(baptismId, onCitation.GetProperty("cites").EnumerateArray().Select(c => c.GetProperty("targetId").GetGuid()));

        // An existing fact is cited and left as it was.
        HttpResponseMessage citeBirth = await SendAsync(HttpMethod.Post, $"/api/citations/{citationId}/facts", new { factId = birthId, quote = "veintitres años de edad" });
        Assert.Equal(HttpStatusCode.OK, citeBirth.StatusCode);
        JsonElement citeBirthBody = await BodyAsync(citeBirth);
        Assert.False(citeBirthBody.GetProperty("created").GetBoolean());
        Assert.Equal(birthId, citeBirthBody.GetProperty("factId").GetGuid());
        JsonElement fatherBirth = Assert.Single(FactsOfType(await PersonAsync(father), "birth"));
        Assert.Equal("abt 1891", fatherBirth.GetProperty("untrusted").GetProperty("dateAsWritten").GetString());
        Assert.False(fatherBirth.GetProperty("unsourced").GetBoolean());
        Assert.Equal("veintitres años de edad", Assert.Single(fatherBirth.GetProperty("citations").EnumerateArray()).GetProperty("untrusted").GetProperty("quote").GetString());

        // A relationship the tree already holds gains the citation and is not written twice.
        HttpResponseMessage existing = await SendAsync(HttpMethod.Post, $"/api/citations/{citationId}/relationships", new
        {
            kind = "parent_child",
            fromPersonId = father,
            toPersonId = child,
            quote = "hijo de Antonio",
        });
        Assert.Equal(HttpStatusCode.OK, existing.StatusCode);
        JsonElement existingBody = await BodyAsync(existing);
        Assert.False(existingBody.GetProperty("created").GetBoolean());
        Assert.Equal(fatherLinkId, existingBody.GetProperty("relationshipId").GetGuid());
        JsonElement[] childRelationships = (await PersonAsync(child)).GetProperty("relationships").EnumerateArray().ToArray();
        JsonElement toFather = Assert.Single(childRelationships, r => r.GetProperty("role").GetString() == "child");
        Assert.Equal(fatherLinkId, toFather.GetProperty("id").GetGuid());
        Assert.False(toFather.GetProperty("unsourced").GetBoolean());

        // A relationship the tree does not hold is written.
        HttpResponseMessage motherLink = await SendAsync(HttpMethod.Post, $"/api/citations/{citationId}/relationships", new
        {
            kind = "parent_child",
            fromPersonId = mother,
            toPersonId = child,
            note = "named second",
        });
        Assert.Equal(HttpStatusCode.OK, motherLink.StatusCode);
        Assert.True((await BodyAsync(motherLink)).GetProperty("created").GetBoolean());
        Assert.Equal(2, (await PersonAsync(child)).GetProperty("relationships").EnumerateArray().Count());

        // A marriage cannot have one person as both spouses; a fact is new or existing, not both nor neither.
        await AssertRefusedAsync(await SendAsync(HttpMethod.Post, $"/api/citations/{citationId}/facts", new
        {
            fact = new { type = "marriage", participants = new[] { new { personId = father, role = "spouse" }, new { personId = father, role = "spouse" } } },
        }));
        await AssertRefusedAsync(await SendAsync(HttpMethod.Post, $"/api/citations/{citationId}/facts", new
        {
            fact = new { type = "residence", participants = new[] { new { personId = father, role = "subject" } } },
            factId = birthId,
        }), "invalid_value");
        await AssertRefusedAsync(await SendAsync(HttpMethod.Post, $"/api/citations/{citationId}/facts", new { quote = "nothing to cite" }), "invalid_value");
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(HttpMethod.Post, $"/api/citations/{Guid.NewGuid()}/facts", new { factId = birthId })).StatusCode);

        // Two facts of one type for one person take the next order each time.
        for (int i = 0; i < 2; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await SendAsync(HttpMethod.Post, $"/api/citations/{citationId}/facts", new
            {
                fact = new { type = "occupation", participants = new[] { new { personId = father, role = "subject" } }, value = $"house {i}" },
            })).StatusCode);
        }

        Assert.Equal([0, 1], FactsOfType(await PersonAsync(father), "occupation").Select(f => f.GetProperty("order").GetInt32()).Order());
    }

    [Fact]
    public async Task A_relationship_added_to_a_citation_with_the_kind_couple_is_refused()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, object? body) => WebTestClient.SendJsonAsync(web, method, url, body, ct);
        Guid citationId = (await (await SendAsync(HttpMethod.Post, "/api/citations", new
        {
            source = new { title = "Loon. Baptisms 1917" },
            citation = new { entryNumber = "3", film = "007", imageNumber = "12" },
        })).Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("citationId").GetGuid();
        Guid parent = await McpTestClient.CreatePersonAsync(client, "Antonio Pantillana", ct);
        Guid child = await McpTestClient.CreatePersonAsync(client, "Vicente Pantillana", ct);

        HttpResponseMessage refused = await SendAsync(HttpMethod.Post, $"/api/citations/{citationId}/relationships", new { kind = "couple", fromPersonId = parent, toPersonId = child });
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Equal("invalid_value", (await refused.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
        Assert.Empty((await WebTestClient.GetOkAsync(web, $"/api/persons/{parent}", ct)).GetProperty("relationships").EnumerateArray());

        HttpResponseMessage accepted = await SendAsync(HttpMethod.Post, $"/api/citations/{citationId}/relationships", new { fromPersonId = parent, toPersonId = child });
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        Assert.Single((await WebTestClient.GetOkAsync(web, $"/api/persons/{parent}", ct)).GetProperty("relationships").EnumerateArray());
    }
}