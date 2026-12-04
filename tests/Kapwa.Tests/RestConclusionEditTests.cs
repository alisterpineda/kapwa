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

        // The marriage fact goes from both spouses and from the citation, and the couple stays.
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
        JsonElement couple = (await PersonAsync(groom)).GetProperty("relationships").EnumerateArray()
            .Single(r => r.GetProperty("kind").GetString() == "couple");

        // The couple goes from both pages.
        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(HttpMethod.Delete, $"/api/relationships/{couple.GetProperty("id").GetGuid()}")).StatusCode);
        foreach (Guid spouse in new[] { groom, bride })
        {
            Assert.DoesNotContain((await PersonAsync(spouse)).GetProperty("relationships").EnumerateArray(), r => r.GetProperty("kind").GetString() == "couple");
        }

        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(HttpMethod.Delete, $"/api/facts/{Guid.NewGuid()}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(HttpMethod.Delete, $"/api/relationships/{Guid.NewGuid()}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(HttpMethod.Delete, $"/api/citation-links/{Guid.NewGuid()}")).StatusCode);
    }
}
