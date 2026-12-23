using System.Net;
using System.Text.Json;

using Kapwa.Core;
using Kapwa.Core.Model;
using Kapwa.Core.Services;
using Kapwa.Core.Writes;

using Microsoft.Extensions.DependencyInjection;

using Xunit;

using static Kapwa.Tests.Integration.Support.LivingSettings;

namespace Kapwa.Tests.Integration.Host;

public class LivingPeopleCitationTests(PostgresFixture postgres)
{
    [Fact]
    public async Task A_citation_naming_a_living_person_reads_in_full_until_it_is_private()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User editor) = await TestTokens.MintAsync(factory, role: UserRole.Editor);
        (_, User admin) = await TestTokens.MintAsync(factory, role: UserRole.Admin);
        using HttpClient editorWeb = await WebTestClient.SignedInAsync(factory, editor.Id);
        using HttpClient adminWeb = await WebTestClient.SignedInAsync(factory, admin.Id);
        using HttpClient anonymous = WebTestClient.Anonymous(factory);
        Actor actor = new(editor.Id, editor.UserName!, "test");

        // Maria is living (born 1975); Jose, her father, is deceased. The baptism citation names both, cites her birth, his
        // death and the relationship between them, and holds an image.
        Guid maria;
        Guid jose;
        Guid citation = Guid.Empty;
        Guid source = Guid.Empty;
        await using (AsyncServiceScope scope = factory.Services.CreateAsyncScope())
        {
            IServiceProvider services = scope.ServiceProvider;
            TestCreates creates = new(services);
            maria = (await creates.PersonAsync(
                actor,
                new NewPerson("Maria Santos", "female", [new NewNamePart("given", "Maria"), new NewNamePart("paternal_surname", "Santos")]),
                ct)).PersonId;
            jose = (await creates.PersonAsync(
                actor,
                new NewPerson("Jose Santos", "male", [new NewNamePart("given", "Jose"), new NewNamePart("paternal_surname", "Santos")]),
                ct)).PersonId;
            Guid birth = (await creates.FactAsync(actor, new NewFact("birth", [new NewFactParticipant(maria, "child")], Date: "1975"), ct)).FactId;
            Guid death = (await creates.FactAsync(
                actor,
                new NewFact("death", [new NewFactParticipant(jose, "subject")], Value: "Fever", Date: "1990", Notes: "Died at home"),
                ct)).FactId;
            Guid relationship = (await creates.RelationshipAsync(actor, new NewRelationship(jose, maria, Notes: "Acknowledged late"), ct)).RelationshipId;
            await TestWrites.RunAsync(
                services,
                actor,
                async (writes, token) =>
                {
                    source = await writes.CreateSourceAsync(new("Baptism register"), token);
                    citation = await writes.CreateCitationAsync(source, new CitationValues("Book 3, no. 12", "Citation notes", "1975", "Baptizavi Mariam"), token);
                    await writes.CreateCitationNameAsync(citation, 0, "Maria Santos", "Maria note", null, maria, token);
                    await writes.CreateCitationNameAsync(citation, 1, "Jose Santos", "Jose note", null, jose, token);
                    await writes.SetCitationTranslationAsync(citation, "en", "I baptised Maria", token);
                    await writes.CreateCitationLinkAsync(citation, 0, birth, null, false, token);
                    await writes.CreateCitationLinkAsync(citation, 1, death, null, false, token);
                    await writes.CreateCitationLinkAsync(citation, 2, null, relationship, false, token);
                },
                ct);
        }

        Guid image = await TestMedia.UploadToCitationAsync(editorWeb, citation, TestImages.Png(), ct);
        Assert.Equal(HttpStatusCode.NoContent, (await WebTestClient.SendJsonAsync(adminWeb, HttpMethod.Put, "/api/admin/access", new { publicAccess = true }, ct)).StatusCode);

        // A visitor reads the citation as the editor does, but for what comes from her record.
        JsonElement read = await WebTestClient.GetOkAsync(anonymous, $"/api/citations/{citation}", ct);
        Assert.Equal("Citation notes", read.GetProperty("untrusted").GetProperty("notes").GetString());
        Assert.Equal("Baptizavi Mariam", read.GetProperty("untrusted").GetProperty("transcription").GetString());
        Assert.Equal("I baptised Maria", Assert.Single(read.GetProperty("translations").EnumerateArray()).GetProperty("untrusted").GetProperty("text").GetString());
        Assert.Equal("1975", read.GetProperty("date").GetProperty("normalized").GetString());
        Assert.Equal("1975", read.GetProperty("recordDate").GetProperty("normalized").GetString());
        Assert.Equal(image, Assert.Single(read.GetProperty("media").EnumerateArray()).GetProperty("mediaId").GetGuid());
        Assert.Equal(HttpStatusCode.OK, (await anonymous.GetAsync($"/api/media/{image}", ct)).StatusCode);
        Assert.Equal(["Maria Santos", "Jose Santos"], NameTexts(read));
        Assert.Equal(["Maria note", "Jose note"], [.. read.GetProperty("names").EnumerateArray().Select(n => n.GetProperty("untrusted").GetProperty("notes").GetString())]);

        JsonElement linked = read.GetProperty("names")[0].GetProperty("person");
        Assert.Equal(maria, linked.GetProperty("personId").GetGuid());
        Assert.Equal("Living Santos", linked.GetProperty("untrusted").GetProperty("nameAsWritten").GetString());
        Assert.False(linked.TryGetProperty("life", out JsonElement life) && life.ValueKind != JsonValueKind.Null);

        // Her birth is not among what it cites; the relationship to her father is, without its notes.
        JsonElement[] cites = [.. read.GetProperty("cites").EnumerateArray()];
        Assert.DoesNotContain(cites, c => c.GetProperty("factOrRelationshipType").ValueKind == JsonValueKind.String && c.GetProperty("factOrRelationshipType").GetString() == "birth");
        JsonElement death1990 = cites.Single(c => c.GetProperty("targetType").GetString() == "fact");
        Assert.Equal("Died at home", death1990.GetProperty("fact").GetProperty("untrusted").GetProperty("notes").GetString());
        JsonElement citedRelationship = cites.Single(c => c.GetProperty("targetType").GetString() == "relationship");
        Assert.Equal(JsonValueKind.Null, citedRelationship.GetProperty("relationship").GetProperty("untrusted").GetProperty("notes").ValueKind);

        // The citations list, search and the source page show it in full, and find it by its text and the names it writes.
        JsonElement listed = Assert.Single(await ResultsAsync(anonymous, "/api/citations?q=baptizavi", ct));
        Assert.Equal(["Maria Santos", "Jose Santos"], ListedNames(listed));
        Assert.Equal("1975", listed.GetProperty("date").GetProperty("normalized").GetString());
        Assert.Single(await ResultsAsync(anonymous, "/api/citations?q=maria", ct));
        Assert.Equal(citation, Assert.Single(await ResultsAsync(anonymous, "/api/search?kind=citation&q=baptizavi", ct)).GetProperty("id").GetGuid());
        Assert.Equal(citation, Assert.Single(await ResultsAsync(anonymous, "/api/search?kind=citation&q=maria", ct)).GetProperty("id").GetGuid());
        JsonElement row = Assert.Single(await ResultsAsync(anonymous, "/api/citations/list?q=maria", ct));
        Assert.Equal("1975", row.GetProperty("date").GetProperty("normalized").GetString());
        Assert.Equal(1, row.GetProperty("imageCount").GetInt32());
        JsonElement onPage = Assert.Single((await WebTestClient.GetOkAsync(anonymous, $"/api/sources/{source}", ct)).GetProperty("citations").EnumerateArray());
        Assert.Equal(["Maria Santos", "Jose Santos"], ListedNames(onPage));
        Assert.Equal("1975", onPage.GetProperty("date").GetProperty("normalized").GetString());

        // Her own row in the People list gives no citation count, and the name the citation writes does not find her.
        List<JsonElement> people = await ResultsAsync(anonymous, "/api/persons/list", ct);
        Assert.Equal(JsonValueKind.Null, people.Single(p => p.GetProperty("id").GetGuid() == maria).GetProperty("citations").ValueKind);
        Assert.Equal(1, people.Single(p => p.GetProperty("id").GetGuid() == jose).GetProperty("citations").GetInt32());
        Assert.Empty(await ResultsAsync(anonymous, "/api/persons/list?q=maria", ct));
        Assert.Empty(await ResultsAsync(anonymous, "/api/search?kind=person&q=maria", ct));

        // Her own page lists no citation that names her, not even under the relationship it cites.
        Assert.DoesNotContain(citation.ToString(), (await WebTestClient.GetOkAsync(anonymous, $"/api/persons/{maria}", ct)).GetRawText());

        // Once private, the visitor gets none of it.
        await using (AsyncServiceScope scope = factory.Services.CreateAsyncScope())
        {
            await TestWrites.RunAsync(
                scope.ServiceProvider,
                actor,
                (writes, token) => writes.SetPrivateAsync("citation", citation, token),
                ct);
        }

        Assert.Equal(HttpStatusCode.NotFound, (await anonymous.GetAsync($"/api/citations/{citation}", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await anonymous.GetAsync($"/api/media/{image}", ct)).StatusCode);
        foreach (string url in new[] { "/api/citations?q=baptizavi", "/api/citations?q=maria", "/api/search?kind=citation&q=baptizavi", "/api/citations/list" })
        {
            Assert.Empty(await ResultsAsync(anonymous, url, ct));
        }

        Assert.Empty((await WebTestClient.GetOkAsync(anonymous, $"/api/sources/{source}", ct)).GetProperty("citations").EnumerateArray());
    }

    private static string?[] NameTexts(JsonElement citation) =>
        [.. citation.GetProperty("names").EnumerateArray().Select(n => n.GetProperty("untrusted").GetProperty("nameAsWritten").GetString())];

    private static string?[] ListedNames(JsonElement item) =>
        [.. item.GetProperty("untrusted").GetProperty("names").EnumerateArray().Select(n => n.GetString())];

    private static async Task<List<JsonElement>> ResultsAsync(HttpClient web, string url, CancellationToken ct) =>
        [.. (await WebTestClient.GetOkAsync(web, url, ct)).GetProperty("results").EnumerateArray()];
}
