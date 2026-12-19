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
            TestCreates creates = new(services);
            maria = (await creates.PersonAsync(
                actor,
                new NewPerson("Maria Santos", "female", [new NewNamePart("given", "Maria"), new NewNamePart("paternal_surname", "Santos")]),
                ct)).PersonId;
            jose = (await creates.PersonAsync(
                actor,
                new NewPerson("Jose Santos", "male", [new NewNamePart("given", "Jose"), new NewNamePart("paternal_surname", "Santos")]),
                ct)).PersonId;
            await creates.FactAsync(actor, new NewFact("birth", [new NewFactParticipant(maria, "child")], Date: "1975"), ct);
            Guid baptism = (await creates.FactAsync(
                actor,
                new NewFact("baptism", [new NewFactParticipant(maria, "child")], Date: "1975", Notes: "Baptised at home"),
                ct)).FactId;
            Guid death = (await creates.FactAsync(
                actor,
                new NewFact("death", [new NewFactParticipant(jose, "subject")], Value: "Fever", Date: "1990", Notes: "Died at home"),
                ct)).FactId;
            Guid relationship = (await creates.RelationshipAsync(
                actor,
                new NewRelationship(jose, maria, Notes: "Godfather"),
                ct)).RelationshipId;
            await TestWrites.RunAsync(
                services,
                actor,
                async (writes, token) =>
                {
                    source = await writes.CreateSourceAsync("Baptism register", null, null, token);
                    citation = await writes.CreateCitationAsync(source, new CitationValues("Book 3, no. 12", "Citation notes", "1975", null), token);
                    await writes.CreateCitationNameAsync(citation, 0, "Maria Santos", "Maria note", null, maria, token);
                    await writes.CreateCitationNameAsync(citation, 1, "Jose Santos", "Jose note", null, jose, token);
                    await writes.CreateCitationLinkAsync(citation, 0, baptism, null, false, token);
                    await writes.CreateCitationLinkAsync(citation, 1, death, null, false, token);
                    await writes.CreateCitationLinkAsync(citation, 2, null, relationship, false, token);
                },
                ct);
        }

        Guid image = await TestMedia.UploadToCitationAsync(editorWeb, citation, TestImages.Png(), ct);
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
        JsonElement cited = cites.Single(c => c.GetProperty("factOrRelationshipType").GetString() == "death");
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

        // Hidden: her name is left out, and the relationship to her is not among what the citation cites.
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

    [Fact]
    public async Task A_citation_naming_a_masked_person_hides_its_transcription_and_translations()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User editor) = await TestTokens.MintAsync(factory, role: UserRole.Editor);
        (_, User admin) = await TestTokens.MintAsync(factory, role: UserRole.Admin);
        using HttpClient editorWeb = await WebTestClient.SignedInAsync(factory, editor.Id);
        using HttpClient adminWeb = await WebTestClient.SignedInAsync(factory, admin.Id);
        using HttpClient anonymous = WebTestClient.Anonymous(factory);

        Guid citation = Guid.Empty;
        await using (AsyncServiceScope scope = factory.Services.CreateAsyncScope())
        {
            IServiceProvider services = scope.ServiceProvider;
            Actor actor = new(editor.Id, editor.UserName!, "test");
            TestCreates creates = new(services);
            Guid maria = (await creates.PersonAsync(
                actor,
                new NewPerson("Maria Santos", "female", [new NewNamePart("given", "Maria"), new NewNamePart("paternal_surname", "Santos")]),
                ct)).PersonId;
            await creates.FactAsync(actor, new NewFact("birth", [new NewFactParticipant(maria, "child")], Date: "1975"), ct);
            await TestWrites.RunAsync(
                services,
                actor,
                async (writes, token) =>
                {
                    Guid source = await writes.CreateSourceAsync("Baptism register", null, null, token);
                    citation = await writes.CreateCitationAsync(source, new CitationValues("Book 3, no. 12", null, "1975", "Baptizavi Mariam"), token);
                    await writes.CreateCitationNameAsync(citation, 0, "Maria Santos", null, null, maria, token);
                    await writes.SetCitationTranslationAsync(citation, "la", "I baptised Maria (Latin)", token);
                    await writes.SetCitationTranslationAsync(citation, "en", "I baptised Maria", token);
                },
                ct);
        }

        Assert.Equal(HttpStatusCode.NoContent, (await WebTestClient.SendJsonAsync(adminWeb, HttpMethod.Put, "/api/admin/access", new { publicAccess = true }, ct)).StatusCode);

        // An editor reads the transcription and the translations in order of language.
        JsonElement whole = await WebTestClient.GetOkAsync(editorWeb, $"/api/citations/{citation}", ct);
        Assert.Equal("Baptizavi Mariam", whole.GetProperty("untrusted").GetProperty("transcription").GetString());
        JsonElement[] translations = whole.GetProperty("translations").EnumerateArray().ToArray();
        Assert.Equal(["en", "la"], translations.Select(t => t.GetProperty("language").GetString()).ToArray());
        Assert.Equal(["English", "Latin"], translations.Select(t => t.GetProperty("languageName").GetString()).ToArray());
        Assert.All(translations, t => Assert.False(t.GetProperty("transcriptionChanged").GetBoolean()));
        Assert.Equal("I baptised Maria", translations[0].GetProperty("untrusted").GetProperty("text").GetString());

        // A masked visitor and a hidden-level visitor read the locator but none of the texts.
        foreach (string level in new[] { "masked", "hidden" })
        {
            await SetVisitorsAsync(adminWeb, Audience(level), ct);
            JsonElement read = await WebTestClient.GetOkAsync(anonymous, $"/api/citations/{citation}", ct);
            Assert.Equal("Book 3, no. 12", read.GetProperty("untrusted").GetProperty("locator").GetString());
            Assert.Equal(JsonValueKind.Null, read.GetProperty("untrusted").GetProperty("transcription").ValueKind);
            Assert.Empty(read.GetProperty("translations").EnumerateArray());
        }
    }

    [Fact]
    public async Task A_masked_citation_withholds_its_dates_and_sorts_as_undated()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User editor) = await TestTokens.MintAsync(factory, role: UserRole.Editor);
        (_, User admin) = await TestTokens.MintAsync(factory, role: UserRole.Admin);
        using HttpClient editorWeb = await WebTestClient.SignedInAsync(factory, editor.Id);
        using HttpClient adminWeb = await WebTestClient.SignedInAsync(factory, admin.Id);
        using HttpClient anonymous = WebTestClient.Anonymous(factory);

        // Ana is living (born 1960); Pedro died in 1990. The register holds three entries naming Pedro: the 1950 one and the
        // 1990 one name him alone, and the 1980 one, their marriage, also names Ana, so its date is her marriage date.
        Guid pedro;
        Guid source = Guid.Empty;
        Guid early = Guid.Empty;
        Guid marriageEntry = Guid.Empty;
        Guid late = Guid.Empty;
        await using (AsyncServiceScope scope = factory.Services.CreateAsyncScope())
        {
            IServiceProvider services = scope.ServiceProvider;
            Actor actor = new(editor.Id, editor.UserName!, "test");
            TestCreates creates = new(services);
            Guid ana = (await creates.PersonAsync(
                actor,
                new NewPerson("Ana Reyes", "female", [new NewNamePart("given", "Ana"), new NewNamePart("paternal_surname", "Reyes")]),
                ct)).PersonId;
            pedro = (await creates.PersonAsync(
                actor,
                new NewPerson("Pedro Cruz", "male", [new NewNamePart("given", "Pedro"), new NewNamePart("paternal_surname", "Cruz")]),
                ct)).PersonId;
            await creates.FactAsync(actor, new NewFact("birth", [new NewFactParticipant(ana, "child")], Date: "1960"), ct);
            Guid death = (await creates.FactAsync(actor, new NewFact("death", [new NewFactParticipant(pedro, "subject")], Date: "1990"), ct)).FactId;
            Guid marriage = (await creates.FactAsync(
                actor,
                new NewFact("marriage", [new NewFactParticipant(ana, "spouse"), new NewFactParticipant(pedro, "spouse")], Date: "1980"),
                ct)).FactId;
            await TestWrites.RunAsync(
                services,
                actor,
                async (writes, token) =>
                {
                    source = await writes.CreateSourceAsync("Parish register", null, null, token);
                    early = await writes.CreateCitationAsync(source, new CitationValues("no. 1", null, "1950", null), token);
                    await writes.CreateCitationNameAsync(early, 0, "Pedro Cruz", null, null, pedro, token);
                    marriageEntry = await writes.CreateCitationAsync(source, new CitationValues("no. 2", null, "1980", null), token);
                    await writes.CreateCitationNameAsync(marriageEntry, 0, "Pedro Cruz", null, null, pedro, token);
                    await writes.CreateCitationNameAsync(marriageEntry, 1, "Ana Reyes", null, null, ana, token);
                    await writes.CreateCitationLinkAsync(marriageEntry, 0, marriage, null, false, token);
                    late = await writes.CreateCitationAsync(source, new CitationValues("no. 3", null, "1990", null), token);
                    await writes.CreateCitationNameAsync(late, 0, "Pedro Cruz", null, null, pedro, token);
                    await writes.CreateCitationLinkAsync(late, 0, death, null, false, token);
                },
                ct);
        }

        Assert.Equal(HttpStatusCode.NoContent, (await WebTestClient.SendJsonAsync(adminWeb, HttpMethod.Put, "/api/admin/access", new { publicAccess = true }, ct)).StatusCode);

        // The editor reads the marriage entry's dates and the register in date order.
        JsonElement whole = await WebTestClient.GetOkAsync(editorWeb, $"/api/citations/{marriageEntry}", ct);
        Assert.Equal("1980", whole.GetProperty("date").GetProperty("normalized").GetString());
        Assert.Equal("1980", whole.GetProperty("recordDate").GetProperty("normalized").GetString());
        Assert.Equal([early, marriageEntry, late], await RegisterAsync(editorWeb, source, ct));

        // Anonymous at the defaults: the masked entry has no date wherever it shows, and the register puts it last, as undated.
        JsonElement read = await WebTestClient.GetOkAsync(anonymous, $"/api/citations/{marriageEntry}", ct);
        Assert.Equal(JsonValueKind.Null, read.GetProperty("date").ValueKind);
        Assert.Equal(JsonValueKind.Null, read.GetProperty("recordDate").ValueKind);
        JsonElement page = await WebTestClient.GetOkAsync(anonymous, $"/api/sources/{source}", ct);
        Assert.Equal([early, late, marriageEntry], [.. page.GetProperty("citations").EnumerateArray().Select(c => c.GetProperty("citationId").GetGuid())]);
        Assert.Equal(JsonValueKind.Null, page.GetProperty("citations")[2].GetProperty("date").ValueKind);
        Assert.Equal("1950", page.GetProperty("citations")[0].GetProperty("date").GetProperty("normalized").GetString());
        JsonElement listed = (await ResultsAsync(anonymous, "/api/citations?q=pedro", ct)).Single(c => c.GetProperty("citationId").GetGuid() == marriageEntry);
        Assert.Equal(JsonValueKind.Null, listed.GetProperty("date").ValueKind);

        // On Pedro's page the marriage shared with Ana has lost its date, and so has its citation link; his named-in entry for
        // the marriage has no date, while the entries naming him alone keep theirs.
        JsonElement pedroPage = await WebTestClient.GetOkAsync(anonymous, $"/api/persons/{pedro}", ct);
        JsonElement married = pedroPage.GetProperty("facts").EnumerateArray().Single(f => f.GetProperty("type").GetString() == "marriage");
        Assert.Equal(JsonValueKind.Null, married.GetProperty("date").ValueKind);
        Assert.Equal(JsonValueKind.Null, Assert.Single(married.GetProperty("citations").EnumerateArray()).GetProperty("recordDate").ValueKind);
        JsonElement[] namedIn = [.. pedroPage.GetProperty("namedIn").EnumerateArray()];
        Assert.Equal(JsonValueKind.Null, namedIn.Single(n => n.GetProperty("citationId").GetGuid() == marriageEntry).GetProperty("recordDate").ValueKind);
        Assert.Equal("1950", namedIn.Single(n => n.GetProperty("citationId").GetGuid() == early).GetProperty("recordDate").GetProperty("normalized").GetString());

        // With Citations in full ticked the entry shows its dates and takes its place in the register again.
        await SetVisitorsAsync(adminWeb, Audience("masked", citationsInFull: true), ct);
        Assert.Equal("1980", (await WebTestClient.GetOkAsync(anonymous, $"/api/citations/{marriageEntry}", ct)).GetProperty("recordDate").GetProperty("normalized").GetString());
        Assert.Equal([early, marriageEntry, late], await RegisterAsync(anonymous, source, ct));
    }

    private static async Task<Guid[]> RegisterAsync(HttpClient web, Guid source, CancellationToken ct) =>
        [.. (await WebTestClient.GetOkAsync(web, $"/api/sources/{source}", ct)).GetProperty("citations").EnumerateArray().Select(c => c.GetProperty("citationId").GetGuid())];

    private static string?[] NameTexts(JsonElement citation) =>
        [.. citation.GetProperty("names").EnumerateArray().Select(n => n.GetProperty("untrusted").GetProperty("nameAsWritten").GetString())];

    private static async Task<List<JsonElement>> ResultsAsync(HttpClient web, string url, CancellationToken ct) =>
        [.. (await WebTestClient.GetOkAsync(web, url, ct)).GetProperty("results").EnumerateArray()];
}
