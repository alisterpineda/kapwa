using System.Net;
using System.Text.Json;

using Kapwa.Core;
using Kapwa.Core.Model;
using Kapwa.Core.Services;
using Kapwa.Core.Writes;

using Microsoft.Extensions.DependencyInjection;

using Xunit;

using static Kapwa.Tests.Integration.Support.LivingSettings;

namespace Kapwa.Tests.Integration.Rest;

public class CitationTextSearchTests(PostgresFixture postgres)
{
    private sealed record Seeded(KapwaApiFactory Factory, HttpClient Editor, HttpClient Anonymous, HttpClient Admin, Guid Fisherman, Guid Plain, Guid Drowned);

    // Three citations. The first holds a transcription and an English translation; the second, of the same source, holds
    // no text; the third sits under a source of its own, names a living person and holds a transcription.
    private async Task<Seeded> SeedAsync(CancellationToken ct)
    {
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        KapwaApiFactory factory = new(connectionString);
        (_, User editor) = await TestTokens.MintAsync(factory, role: UserRole.Editor);
        (_, User admin) = await TestTokens.MintAsync(factory, role: UserRole.Admin);
        HttpClient editorWeb = await WebTestClient.SignedInAsync(factory, editor.Id);
        HttpClient adminWeb = await WebTestClient.SignedInAsync(factory, admin.Id);
        HttpClient anonymous = WebTestClient.Anonymous(factory);

        Guid first = Guid.Empty;
        Guid second = Guid.Empty;
        Guid third = Guid.Empty;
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
                    Guid register = await writes.CreateSourceAsync(new("Baptism register"), token);
                    first = await writes.CreateCitationAsync(register, new CitationValues("no. 1", null, null, "Joséphum filium\nlegitimum"), token);
                    await writes.SetCitationTranslationAsync(first, "en", "lawful son of the fisherman", token);
                    second = await writes.CreateCitationAsync(register, new CitationValues("no. 2", null, null, null), token);
                    Guid chronicle = await writes.CreateSourceAsync(new("Parish chronicle"), token);
                    third = await writes.CreateCitationAsync(chronicle, new CitationValues("p. 4", null, "1975", "drowned fisherman"), token);
                    await writes.CreateCitationNameAsync(third, 0, "Maria Santos", null, null, maria, token);
                },
                ct);
        }

        Assert.Equal(HttpStatusCode.NoContent, (await WebTestClient.SendJsonAsync(adminWeb, HttpMethod.Put, "/api/admin/access", new { publicAccess = true }, ct)).StatusCode);
        await SetPublicAsync(adminWeb, Audience("masked"), ct);
        return new Seeded(factory, editorWeb, anonymous, adminWeb, first, second, third);
    }

    private static async Task<Guid[]> SearchAsync(HttpClient web, string query, CancellationToken ct) =>
        await IdsAsync(web, $"/api/search?kind=citation&q={Uri.EscapeDataString(query)}", ct);

    private static async Task<Guid[]> BrowseAsync(HttpClient web, string query, CancellationToken ct) =>
        await IdsAsync(web, $"/api/citations?q={Uri.EscapeDataString(query)}", ct);

    private static async Task<Guid[]> AllAsync(HttpClient web, string query, CancellationToken ct) =>
        IdsOf((await WebTestClient.GetOkAsync(web, $"/api/search/all?q={Uri.EscapeDataString(query)}", ct)).GetProperty("citations"));

    private static async Task<Guid[]> IdsAsync(HttpClient web, string url, CancellationToken ct) =>
        IdsOf(await WebTestClient.GetOkAsync(web, url, ct));

    private static Guid[] IdsOf(JsonElement results) =>
        [.. results.GetProperty("results").EnumerateArray().Select(r => r.TryGetProperty("citationId", out JsonElement id) ? id.GetGuid() : r.GetProperty("id").GetGuid()).Order()];

    private static Guid[] Sorted(params Guid[] ids) => [.. ids.Order()];

    [Fact]
    public async Task A_citation_is_found_by_words_in_its_transcription_or_a_translation_even_when_it_names_a_living_person()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Seeded s = await SeedAsync(ct);
        await using KapwaApiFactory factory = s.Factory;
        using HttpClient editor = s.Editor;
        using HttpClient anonymous = s.Anonymous;
        using HttpClient admin = s.Admin;

        foreach (Func<HttpClient, string, CancellationToken, Task<Guid[]>> find in new Func<HttpClient, string, CancellationToken, Task<Guid[]>>[] { SearchAsync, BrowseAsync, AllAsync })
        {
            Assert.Equal([s.Fisherman], await find(editor, "josephum FILIUM legitimum", ct));
            Assert.Equal(Sorted(s.Fisherman, s.Drowned), await find(editor, "fisherman", ct));
            Assert.Equal([s.Drowned], await find(editor, "drowned", ct));

            Assert.Equal(Sorted(s.Fisherman, s.Drowned), await find(s.Anonymous, "fisherman", ct));
            Assert.Equal([s.Drowned], await find(s.Anonymous, "drowned", ct));
            Assert.Equal([s.Drowned], await find(s.Anonymous, "chronicle", ct));
        }
    }

    [Fact]
    public async Task The_citations_list_finds_a_citation_by_its_texts_even_when_it_names_a_living_person()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Seeded s = await SeedAsync(ct);
        await using KapwaApiFactory factory = s.Factory;
        using HttpClient editor = s.Editor;
        using HttpClient anonymous = s.Anonymous;
        using HttpClient admin = s.Admin;

        JsonElement found = await WebTestClient.GetOkAsync(editor, "/api/citations/list?q=fisherman", ct);
        Assert.Equal(Sorted(s.Fisherman, s.Drowned), IdsOf(found));
        Assert.Equal(2, found.GetProperty("total").GetInt32());
        Assert.Equal([s.Fisherman], IdsOf(await WebTestClient.GetOkAsync(editor, "/api/citations/list?q=FILIUM%20legitimum", ct)));

        JsonElement answered = await WebTestClient.GetOkAsync(anonymous, "/api/citations/list?q=fisherman", ct);
        Assert.Equal(Sorted(s.Fisherman, s.Drowned), IdsOf(answered));
        Assert.Equal(2, answered.GetProperty("total").GetInt32());
        Assert.Equal([s.Drowned], IdsOf(await WebTestClient.GetOkAsync(anonymous, "/api/citations/list?q=drowned", ct)));
    }
}
