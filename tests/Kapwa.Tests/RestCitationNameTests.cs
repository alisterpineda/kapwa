using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Kapwa.Core;
using Kapwa.Core.Model;

using Xunit;

namespace Kapwa.Tests;

public class RestCitationNameTests(PostgresFixture postgres)
{
    [Fact]
    public async Task A_citations_names_are_added_edited_linked_unlinked_and_removed()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User user, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, object? body) => WebTestClient.SendJsonAsync(web, method, url, body, ct);
        async Task<JsonElement> BodyAsync(HttpResponseMessage response) => await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        Task<JsonElement> CitationAsync(Guid id) => WebTestClient.GetOkAsync(web, $"/api/citations/{id}", ct);
        Task<JsonElement> PersonAsync(Guid id) => WebTestClient.GetOkAsync(web, $"/api/persons/{id}", ct);
        async Task<Guid> OkIdAsync(HttpResponseMessage response, string property = "id")
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return (await BodyAsync(response)).GetProperty(property).GetGuid();
        }

        Guid citationId = await OkIdAsync(await SendAsync(HttpMethod.Post, "/api/citations", new
        {
            source = new { title = "Loon. Baptisms 1900–1905" },
            citation = new { entryNumber = "3", film = "007", imageNumber = "12" },
        }), "citationId");
        Guid existingPerson = await OkIdAsync(await SendAsync(HttpMethod.Post, "/api/persons", new { nameAsWritten = "Antonio Molinsa" }));

        Guid first = await OkIdAsync(await SendAsync(HttpMethod.Post, $"/api/citations/{citationId}/names", new { nameAsWritten = "Antonio" }));
        Guid second = await OkIdAsync(await SendAsync(HttpMethod.Post, $"/api/citations/{citationId}/names", new { nameAsWritten = "Vicente", description = "padrino" }));
        Guid third = await OkIdAsync(await SendAsync(HttpMethod.Post, $"/api/citations/{citationId}/names", new { nameAsWritten = "Josefa" }));

        JsonElement[] Names(JsonElement citation) => citation.GetProperty("names").EnumerateArray().ToArray();
        JsonElement[] names = Names(await CitationAsync(citationId));
        Assert.Equal([first, second, third], names.Select(n => n.GetProperty("id").GetGuid()));
        Assert.Equal([0, 1, 2], names.Select(n => n.GetProperty("position").GetInt32()));
        Assert.Equal("padrino", names[1].GetProperty("untrusted").GetProperty("description").GetString());

        // The old routes are gone, and the stored name stays as it was.
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(HttpMethod.Put, $"/api/citation-names/{first}/person", new { personId = existingPerson })).StatusCode);
        foreach ((HttpMethod method, string path, object? body) in new (HttpMethod, string, object?)[]
        {
            (HttpMethod.Put, $"/api/entry-names/{first}", new { nameAsWritten = "Changed" }),
            (HttpMethod.Delete, $"/api/entry-names/{first}", null),
            (HttpMethod.Put, $"/api/entry-names/{first}/person", new { personId = existingPerson }),
            (HttpMethod.Delete, $"/api/entry-names/{first}/person", null),
        })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(method, path, body)).StatusCode);
        }
        JsonElement kept = Names(await CitationAsync(citationId))[0];
        Assert.Equal("Antonio", kept.GetProperty("untrusted").GetProperty("nameAsWritten").GetString());
        Assert.Equal(existingPerson, kept.GetProperty("person").GetProperty("personId").GetGuid());
        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(HttpMethod.Delete, $"/api/citation-names/{first}/person", null)).StatusCode);

        // Editing changes the spelling and keeps the position.
        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(HttpMethod.Put, $"/api/citation-names/{first}", new { nameAsWritten = "Antonio Molinsa y Cruz" })).StatusCode);
        JsonElement edited = Names(await CitationAsync(citationId))[0];
        Assert.Equal("Antonio Molinsa y Cruz", edited.GetProperty("untrusted").GetProperty("nameAsWritten").GetString());
        Assert.Equal(0, edited.GetProperty("position").GetInt32());

        // Linking to an existing person.
        Assert.Equal(existingPerson, await OkIdAsync(await SendAsync(HttpMethod.Put, $"/api/citation-names/{first}/person", new { personId = existingPerson }), "personId"));
        Assert.Equal(existingPerson, Names(await CitationAsync(citationId))[0].GetProperty("person").GetProperty("personId").GetGuid());
        JsonElement citations = (await PersonAsync(existingPerson)).GetProperty("namedIn");
        JsonElement citation = Assert.Single(citations.EnumerateArray());
        Assert.Equal(citationId, citation.GetProperty("citationId").GetGuid());
        Assert.Equal("Antonio Molinsa y Cruz", citation.GetProperty("untrusted").GetProperty("nameAsWritten").GetString());

        // Linking to a new person made in the same batch.
        Guid made = await OkIdAsync(await SendAsync(HttpMethod.Put, $"/api/citation-names/{second}/person", new { person = new { nameAsWritten = "Vicente Pantillana" } }), "personId");
        JsonElement search = await WebTestClient.GetOkAsync(web, "/api/search?q=pantillana", ct);
        Assert.Contains(made, search.GetProperty("results").EnumerateArray().Select(h => h.GetProperty("id").GetGuid()));

        // A name that has a person is not linked again.
        Guid other = await OkIdAsync(await SendAsync(HttpMethod.Post, "/api/persons", new { nameAsWritten = "Josefa Cruz" }));
        HttpResponseMessage again = await SendAsync(HttpMethod.Put, $"/api/citation-names/{first}/person", new { personId = other });
        Assert.Equal(HttpStatusCode.BadRequest, again.StatusCode);
        Assert.Equal("already_linked", (await BodyAsync(again)).GetProperty("code").GetString());

        // Both or neither of person and new person is refused.
        HttpResponseMessage both = await SendAsync(HttpMethod.Put, $"/api/citation-names/{third}/person", new { personId = other, person = new { nameAsWritten = "X" } });
        Assert.Equal(HttpStatusCode.BadRequest, both.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(HttpMethod.Put, $"/api/citation-names/{third}/person", new { })).StatusCode);

        // Unlinking leaves the name with no person and takes the citation off the person's page.
        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(HttpMethod.Delete, $"/api/citation-names/{first}/person", null)).StatusCode);
        Assert.Equal(JsonValueKind.Null, Names(await CitationAsync(citationId))[0].GetProperty("person").ValueKind);
        Assert.Empty((await PersonAsync(existingPerson)).GetProperty("namedIn").EnumerateArray());

        // Removing a name, then adding one, takes the next position and not the freed one.
        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(HttpMethod.Delete, $"/api/citation-names/{second}", null)).StatusCode);
        Assert.Equal(2, Names(await CitationAsync(citationId)).Length);
        Guid fourth = await OkIdAsync(await SendAsync(HttpMethod.Post, $"/api/citations/{citationId}/names", new { nameAsWritten = "Maria", personId = other }));
        JsonElement added = Names(await CitationAsync(citationId)).Single(n => n.GetProperty("id").GetGuid() == fourth);
        Assert.Equal(3, added.GetProperty("position").GetInt32());
        Assert.Equal(other, added.GetProperty("person").GetProperty("personId").GetGuid());

        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(HttpMethod.Post, $"/api/citations/{Guid.NewGuid()}/names", new { nameAsWritten = "Nobody" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(HttpMethod.Delete, $"/api/citation-names/{Guid.NewGuid()}", null)).StatusCode);
    }
}
