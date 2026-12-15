using System.Net;
using System.Text.Json;

using Kapwa.Core;
using Kapwa.Core.Conclusions;
using Kapwa.Core.Model;
using Kapwa.Core.Services;

using Microsoft.Extensions.DependencyInjection;

using Xunit;

using static Kapwa.Tests.LivingSettings;

namespace Kapwa.Tests;

public class LivingPeopleCitationTests(PostgresFixture postgres)
{
    [Fact]
    public async Task A_citation_naming_a_masked_person_keeps_its_locator_and_hides_its_text_and_images()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User editor) = await TestTokens.MintAsync(factory, role: UserRole.Editor);
        (_, User admin) = await TestTokens.MintAsync(factory, role: UserRole.Admin);
        using HttpClient editorWeb = await WebTestClient.SignedInAsync(factory, editor.Id);
        using HttpClient adminWeb = await WebTestClient.SignedInAsync(factory, admin.Id);
        using HttpClient anonymous = WebTestClient.Anonymous(factory);

        // Maria is living (born 1975); Jose, who stood godfather at her baptism, is deceased. The baptism citation names both,
        // cites the baptism, Jose's death and the relationship from Jose to Maria, and holds an image.
        Guid maria;
        Guid jose;
        Guid citation = Guid.Empty;
        Guid source = Guid.Empty;
        await using (AsyncServiceScope scope = factory.Services.CreateAsyncScope())
        {
            IServiceProvider services = scope.ServiceProvider;
            Actor actor = new(editor.Id, editor.UserName!, "test");
            ConclusionService conclusions = services.GetRequiredService<ConclusionService>();
            maria = (await conclusions.CreateAsync(
                actor,
                new NewConclusion("person", new NewPerson("Maria Santos", "female", [new NewNamePart("given", "Maria"), new NewNamePart("paternal_surname", "Santos")])),
                ct)).Id;
            jose = (await conclusions.CreateAsync(
                actor,
                new NewConclusion("person", new NewPerson("Jose Santos", "male", [new NewNamePart("given", "Jose"), new NewNamePart("paternal_surname", "Santos")])),
                ct)).Id;
            await conclusions.CreateAsync(actor, new NewConclusion("fact", Fact: new NewFact("birth", [new NewFactParticipant(maria, "child")], Date: "1975")), ct);
            Guid baptism = (await conclusions.CreateAsync(
                actor,
                new NewConclusion("fact", Fact: new NewFact("baptism", [new NewFactParticipant(maria, "child")], Date: "1975", Notes: "Baptised at home")),
                ct)).Id;
            Guid death = (await conclusions.CreateAsync(
                actor,
                new NewConclusion("fact", Fact: new NewFact("death", [new NewFactParticipant(jose, "subject")], Value: "Fever", Date: "1990", Notes: "Died at home")),
                ct)).Id;
            Guid relationship = (await conclusions.CreateAsync(
                actor,
                new NewConclusion("relationship", Relationship: new NewRelationship(jose, maria, Notes: "Godfather")),
                ct)).Id;
            await TestWrites.RunAsync(
                services,
                actor,
                async (writes, token) =>
                {
                    source = await writes.CreateSourceAsync("Baptism register", null, null, null, token);
                    citation = await writes.CreateCitationAsync(source, "Book 3, no. 12", "Citation notes", "1975", token);
                    await writes.CreateCitationNameAsync(citation, 0, "Maria Santos", "Maria note", maria, token);
                    await writes.CreateCitationNameAsync(citation, 1, "Jose Santos", "Jose note", jose, token);
                    await writes.CreateCitationLinkAsync(citation, 0, baptism, null, false, token);
                    await writes.CreateCitationLinkAsync(citation, 1, death, null, false, token);
                    await writes.CreateCitationLinkAsync(citation, 2, null, relationship, false, token);
                },
                ct);
        }

        Guid image = await TestMedia.UploadToCitationAsync(editorWeb, citation, TestMedia.Png(), ct);
        Assert.Equal(HttpStatusCode.NoContent, (await WebTestClient.SendJsonAsync(adminWeb, HttpMethod.Put, "/api/admin/access", new { publicAccess = true }, ct)).StatusCode);

        // The editor reads the citation whole.
        JsonElement whole = await WebTestClient.GetOkAsync(editorWeb, $"/api/citations/{citation}", ct);
        Assert.Equal("Citation notes", whole.GetProperty("untrusted").GetProperty("notes").GetString());
        Assert.Equal(image, Assert.Single(whole.GetProperty("media").EnumerateArray()).GetProperty("mediaId").GetGuid());
        Assert.Equal(["Maria Santos", "Jose Santos"], NameTexts(whole));

        // Anonymous at the defaults: the locator and source title stay, the names are masked, and the text and images go.
        JsonElement read = await WebTestClient.GetOkAsync(anonymous, $"/api/citations/{citation}", ct);
        Assert.Equal("Book 3, no. 12", read.GetProperty("untrusted").GetProperty("locator").GetString());
        Assert.Equal(JsonValueKind.Null, read.GetProperty("untrusted").GetProperty("notes").ValueKind);
        Assert.Equal("Baptism register", read.GetProperty("source").GetProperty("untrusted").GetProperty("title").GetString());
        Assert.Empty(read.GetProperty("media").EnumerateArray());
        Assert.Equal(["Living Santos", "Jose Santos"], NameTexts(read));
        Assert.All(read.GetProperty("names").EnumerateArray(), n => Assert.Equal(JsonValueKind.Null, n.GetProperty("untrusted").GetProperty("notes").ValueKind));
        JsonElement[] cites = read.GetProperty("cites").EnumerateArray().ToArray();
        JsonElement cited = cites.Single(c => c.GetProperty("conclusionType").GetString() == "death");
        Assert.Equal(JsonValueKind.Null, cited.GetProperty("fact").GetProperty("untrusted").GetProperty("value").ValueKind);
        Assert.Equal(JsonValueKind.Null, cited.GetProperty("fact").GetProperty("untrusted").GetProperty("notes").ValueKind);
        JsonElement citedRelationship = cites.Single(c => c.GetProperty("targetType").GetString() == "relationship");
        Assert.Equal(JsonValueKind.Null, citedRelationship.GetProperty("relationship").GetProperty("untrusted").GetProperty("notes").ValueKind);

        // Citation lists, search and the source page show the names masked, and the text search does not match the masked name.
        Assert.Empty(await ResultsAsync(anonymous, "/api/citations?q=maria", ct));
        Assert.Empty(await ResultsAsync(anonymous, "/api/search?kind=citation&q=maria", ct));
        JsonElement listed = Assert.Single(await ResultsAsync(anonymous, "/api/citations?q=jose", ct));
        Assert.Equal(["Living Santos", "Jose Santos"], listed.GetProperty("untrusted").GetProperty("names").EnumerateArray().Select(n => n.GetString()).ToArray());
        Assert.Equal(citation, Assert.Single(await ResultsAsync(anonymous, "/api/search?kind=citation&q=jose", ct)).GetProperty("id").GetGuid());
        JsonElement page = await WebTestClient.GetOkAsync(anonymous, $"/api/sources/{source}", ct);
        JsonElement onPage = Assert.Single(page.GetProperty("citations").EnumerateArray());
        Assert.Equal("Book 3, no. 12", onPage.GetProperty("untrusted").GetProperty("locator").GetString());
        Assert.Equal(["Living Santos", "Jose Santos"], onPage.GetProperty("untrusted").GetProperty("names").EnumerateArray().Select(n => n.GetString()).ToArray());

        // The godfather's page lists his named-in listing without notes, and his death fact's citation link shows Maria masked.
        JsonElement josePage = await WebTestClient.GetOkAsync(anonymous, $"/api/persons/{jose}", ct);
        JsonElement namedIn = Assert.Single(josePage.GetProperty("namedIn").EnumerateArray());
        Assert.Equal("Jose Santos", namedIn.GetProperty("untrusted").GetProperty("nameAsWritten").GetString());
        Assert.Equal(JsonValueKind.Null, namedIn.GetProperty("untrusted").GetProperty("notes").ValueKind);
        JsonElement link = Assert.Single(Assert.Single(josePage.GetProperty("facts").EnumerateArray()).GetProperty("citations").EnumerateArray());
        Assert.Equal(["Living Santos", "Jose Santos"], link.GetProperty("untrusted").GetProperty("names").EnumerateArray().Select(n => n.GetString()).ToArray());

        // With Facts ticked but Citations in full off, the citations rule still withholds her name from the text search.
        await SetVisitorsAsync(adminWeb, Audience("masked", facts: true), ct);
        Assert.Empty(await ResultsAsync(anonymous, "/api/citations?q=maria", ct));
        Assert.Empty(await ResultsAsync(anonymous, "/api/search?kind=citation&q=maria", ct));

        // With Citations in full ticked the citation reads as the editor sees it.
        await SetVisitorsAsync(adminWeb, Audience("masked", citationsInFull: true), ct);
        JsonElement full = await WebTestClient.GetOkAsync(anonymous, $"/api/citations/{citation}", ct);
        Assert.Equal("Citation notes", full.GetProperty("untrusted").GetProperty("notes").GetString());
        Assert.Equal(image, Assert.Single(full.GetProperty("media").EnumerateArray()).GetProperty("mediaId").GetGuid());
        Assert.Equal(["Maria Santos", "Jose Santos"], NameTexts(full));
        Assert.Equal(citation, Assert.Single(await ResultsAsync(anonymous, "/api/citations?q=maria", ct)).GetProperty("citationId").GetGuid());

        // Hidden: her name is left out, and the relationship to her is not among the cited conclusions.
        await SetVisitorsAsync(adminWeb, Audience("hidden"), ct);
        JsonElement hidden = await WebTestClient.GetOkAsync(anonymous, $"/api/citations/{citation}", ct);
        Assert.Equal(["Jose Santos"], NameTexts(hidden));
        Assert.DoesNotContain(hidden.GetProperty("cites").EnumerateArray(), c => c.GetProperty("targetType").GetString() == "relationship");
        Assert.Equal(JsonValueKind.Null, hidden.GetProperty("untrusted").GetProperty("notes").ValueKind);
        Assert.Empty(hidden.GetProperty("media").EnumerateArray());
        JsonElement hiddenListed = Assert.Single(await ResultsAsync(anonymous, "/api/citations?q=jose", ct));
        Assert.Equal(["Jose Santos"], hiddenListed.GetProperty("untrusted").GetProperty("names").EnumerateArray().Select(n => n.GetString()).ToArray());
        Assert.DoesNotContain(hiddenListed.GetProperty("personIds").EnumerateArray(), p => p.GetGuid() == maria);
    }

    private static string?[] NameTexts(JsonElement citation) =>
        [.. citation.GetProperty("names").EnumerateArray().Select(n => n.GetProperty("untrusted").GetProperty("nameAsWritten").GetString())];

    private static async Task<List<JsonElement>> ResultsAsync(HttpClient web, string url, CancellationToken ct) =>
        [.. (await WebTestClient.GetOkAsync(web, url, ct)).GetProperty("results").EnumerateArray()];
}
