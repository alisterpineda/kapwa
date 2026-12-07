using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Kapwa.Core.Model;

using ModelContextProtocol.Client;

using Xunit;

namespace Kapwa.Tests;

public class RestConclusionEditTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Notes_on_a_fact_and_a_relationship_are_saved_read_back_and_cleared_when_left_out()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        LoadedCitation citation = await TestCitations.LoadMarriageAsync(client, ct);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        Guid groom = citation.Persons["groom"];
        Guid groomFather = citation.Persons["groomFather"];
        Task<JsonElement> PersonAsync(Guid id) => WebTestClient.GetOkAsync(web, $"/api/persons/{id}", ct);
        Task<HttpResponseMessage> SendAsync(string url, object body) => WebTestClient.SendJsonAsync(web, HttpMethod.Put, url, body, ct);

        JsonElement residence = (await PersonAsync(groom)).GetProperty("facts").EnumerateArray().Single(f => f.GetProperty("type").GetString() == "residence");
        Guid factId = residence.GetProperty("id").GetGuid();
        JsonElement parentChild = (await PersonAsync(groomFather)).GetProperty("relationships").EnumerateArray()
            .Single(r => r.GetProperty("otherPerson").GetProperty("personId").GetGuid() == groom);
        Guid relationshipId = parentChild.GetProperty("id").GetGuid();
        string relationshipType = parentChild.GetProperty("relationshipType").GetString()!;
        string status = parentChild.GetProperty("status").GetString()!;
        Assert.Equal(JsonValueKind.Null, residence.GetProperty("untrusted").GetProperty("notes").ValueKind);
        Assert.Equal(JsonValueKind.Null, parentChild.GetProperty("untrusted").GetProperty("notes").ValueKind);

        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync($"/api/facts/{factId}", new { value = (string?)null, notes = "Seen on the 1914 roll." })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync($"/api/relationships/{relationshipId}", new { relationshipType, status, notes = "Named in the margin." })).StatusCode);

        async Task AssertNotesAsync(string? factNotes, string? relationshipNotes)
        {
            JsonElement person = await PersonAsync(groom);
            Assert.Equal(factNotes, person.GetProperty("facts").EnumerateArray().Single(f => f.GetProperty("id").GetGuid() == factId)
                .GetProperty("untrusted").GetProperty("notes").GetString());
            JsonElement father = await PersonAsync(groomFather);
            Assert.Equal(relationshipNotes, father.GetProperty("relationships").EnumerateArray().Single(r => r.GetProperty("id").GetGuid() == relationshipId)
                .GetProperty("untrusted").GetProperty("notes").GetString());
            JsonElement[] cites = (await WebTestClient.GetOkAsync(web, $"/api/citations/{citation.CitationId}", ct)).GetProperty("cites").EnumerateArray().ToArray();
            Assert.Equal(factNotes, cites.Single(c => c.GetProperty("targetId").GetGuid() == factId)
                .GetProperty("fact").GetProperty("untrusted").GetProperty("notes").GetString());
            Assert.Equal(relationshipNotes, cites.Single(c => c.GetProperty("targetId").GetGuid() == relationshipId)
                .GetProperty("relationship").GetProperty("untrusted").GetProperty("notes").GetString());
        }

        await AssertNotesAsync("Seen on the 1914 roll.", "Named in the margin.");

        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync($"/api/facts/{factId}", new { value = (string?)null })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync($"/api/relationships/{relationshipId}", new { relationshipType, status })).StatusCode);
        await AssertNotesAsync(null, null);
    }

    [Fact]
    public async Task A_fact_a_relationship_and_a_citation_link_are_edited_and_removed_and_the_rest_of_the_citation_stands()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        LoadedCitation citation = await TestCitations.LoadMarriageAsync(client, ct);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        Guid groom = citation.Persons["groom"];
        Guid bride = citation.Persons["bride"];
        Guid groomFather = citation.Persons["groomFather"];

        Task<JsonElement> PersonAsync(Guid id) => WebTestClient.GetOkAsync(web, $"/api/persons/{id}", ct);
        Task<JsonElement> CitationAsync() => WebTestClient.GetOkAsync(web, $"/api/citations/{citation.CitationId}", ct);
        static JsonElement FactOfType(JsonElement person, string type) =>
            person.GetProperty("facts").EnumerateArray().Single(f => f.GetProperty("type").GetString() == type);
        Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, object? body = null) => WebTestClient.SendJsonAsync(web, method, url, body, ct);

        // A fact's date and place change and its citation stays attached.
        Guid dolores = await McpTestClient.CreatePlaceAsync(client, "Dolores", null, ct);
        JsonElement residence = FactOfType(await PersonAsync(groom), "residence");
        Guid residenceId = residence.GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(HttpMethod.Put, $"/api/facts/{residenceId}", new
        {
            value = (string?)null,
            dateAsWritten = "18 Nov 1914",
            date = "18 Nov 1914",
            placeAsWritten = "Dolores",
            placeId = dolores,
        })).StatusCode);
        JsonElement edited = FactOfType(await PersonAsync(groom), "residence");
        Assert.Equal(residenceId, edited.GetProperty("id").GetGuid());
        Assert.Equal(new DateOnly(1914, 11, 18).ToString("yyyy-MM-dd"), edited.GetProperty("date").GetProperty("sortDate").GetString());
        Assert.Equal(dolores, edited.GetProperty("place").GetProperty("id").GetGuid());
        Assert.Equal("18 Nov 1914", edited.GetProperty("untrusted").GetProperty("dateAsWritten").GetString());
        Assert.False(edited.GetProperty("unsourced").GetBoolean());
        Assert.Single(edited.GetProperty("citations").EnumerateArray());

        // A marital status holds only a known status.
        Guid maritalId = FactOfType(await PersonAsync(groom), "marital_status").GetProperty("id").GetGuid();
        HttpResponseMessage bachelor = await SendAsync(HttpMethod.Put, $"/api/facts/{maritalId}", new { value = "bachelor", date = "17 Nov 1914" });
        Assert.Equal(HttpStatusCode.BadRequest, bachelor.StatusCode);
        Assert.Equal("invalid_value", (await bachelor.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());

        // A relationship's status changes.
        JsonElement fatherToGroom = (await PersonAsync(groomFather)).GetProperty("relationships").EnumerateArray()
            .Single(r => r.GetProperty("otherPerson").GetProperty("personId").GetGuid() == groom);
        Guid parentChildId = fatherToGroom.GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(
            HttpMethod.Put,
            $"/api/relationships/{parentChildId}",
            new { relationshipType = fatherToGroom.GetProperty("relationshipType").GetString(), status = "challenged" })).StatusCode);
        JsonElement challenged = (await PersonAsync(groomFather)).GetProperty("relationships").EnumerateArray()
            .Single(r => r.GetProperty("id").GetGuid() == parentChildId);
        Assert.Equal("challenged", challenged.GetProperty("status").GetString());

        // A citation link's quote changes.
        Guid linkId = challenged.GetProperty("citations").EnumerateArray().Single().GetProperty("citationLinkId").GetGuid();
        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(HttpMethod.Put, $"/api/citation-links/{linkId}", new { quote = "hijo legitimo de", note = "checked" })).StatusCode);
        JsonElement changed = (await CitationAsync()).GetProperty("cites").EnumerateArray().Single(c => c.GetProperty("citationLinkId").GetGuid() == linkId);
        Assert.Equal("hijo legitimo de", changed.GetProperty("untrusted").GetProperty("quote").GetString());
        Assert.Equal("checked", changed.GetProperty("untrusted").GetProperty("note").GetString());

        // One of the birth fact's two citation links goes and the fact keeps the other.
        JsonElement birth = FactOfType(await PersonAsync(groom), "birth");
        Guid birthId = birth.GetProperty("id").GetGuid();
        JsonElement[] birthLinks = birth.GetProperty("citations").EnumerateArray().ToArray();
        Assert.True(birthLinks.Length >= 2);
        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(HttpMethod.Delete, $"/api/citation-links/{birthLinks[0].GetProperty("citationLinkId").GetGuid()}")).StatusCode);
        JsonElement birthAfter = (await PersonAsync(groom)).GetProperty("facts").EnumerateArray().Single(f => f.GetProperty("id").GetGuid() == birthId);
        Assert.Equal(birthLinks.Length - 1, birthAfter.GetProperty("citations").GetArrayLength());
        Assert.False(birthAfter.GetProperty("unsourced").GetBoolean());

        // The marriage fact goes from both spouses and from the citation, and the parent-child relationship stays.
        Guid marriageId = FactOfType(await PersonAsync(groom), "marriage").GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(HttpMethod.Delete, $"/api/facts/{marriageId}")).StatusCode);
        foreach (Guid spouse in new[] { groom, bride })
        {
            Assert.DoesNotContain((await PersonAsync(spouse)).GetProperty("facts").EnumerateArray(), f => f.GetProperty("type").GetString() == "marriage");
        }

        JsonElement read = await CitationAsync();
        Assert.DoesNotContain(
            read.GetProperty("cites").EnumerateArray().Where(c => !c.GetProperty("targetDeleted").GetBoolean()),
            c => c.GetProperty("targetId").GetGuid() == marriageId);

        // The parent-child relationship goes from both pages.
        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(HttpMethod.Delete, $"/api/relationships/{parentChildId}")).StatusCode);
        foreach (Guid person in new[] { groomFather, groom })
        {
            Assert.DoesNotContain((await PersonAsync(person)).GetProperty("relationships").EnumerateArray(), r => r.GetProperty("id").GetGuid() == parentChildId);
        }

        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(HttpMethod.Delete, $"/api/facts/{Guid.NewGuid()}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(HttpMethod.Delete, $"/api/relationships/{Guid.NewGuid()}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(HttpMethod.Delete, $"/api/citation-links/{Guid.NewGuid()}")).StatusCode);
    }

    [Fact]
    public async Task A_fact_update_refuses_a_value_its_type_does_not_take()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);
        Guid person = await McpTestClient.CreatePersonAsync(client, "Ana Cruz", ct);
        Guid birth = await McpTestClient.AddFactAsync(client, "birth", "child", person, null, ct);
        Guid occupation = await McpTestClient.AddFactAsync(client, "occupation", "subject", person, null, ct);
        Task<HttpResponseMessage> PutAsync(Guid id, object body) => WebTestClient.SendJsonAsync(web, HttpMethod.Put, $"/api/facts/{id}", body, ct);

        HttpResponseMessage refused = await PutAsync(birth, new { value = "x" });
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Equal("invalid_value", (await refused.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
        JsonElement stored = (await WebTestClient.GetOkAsync(web, $"/api/persons/{person}", ct)).GetProperty("facts").EnumerateArray()
            .Single(f => f.GetProperty("id").GetGuid() == birth);
        Assert.Equal(JsonValueKind.Null, stored.GetProperty("untrusted").GetProperty("value").ValueKind);

        Assert.Equal(HttpStatusCode.NoContent, (await PutAsync(birth, new { value = (string?)null, date = "1890" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await PutAsync(occupation, new { value = "carpintero" })).StatusCode);
    }
}
