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

    private static async Task<Guid[]> ListAsync(HttpClient web, string query, CancellationToken ct) =>
        await IdsAsync(web, $"/api/citations/list?q={Uri.EscapeDataString(query)}", ct);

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

    [Fact]
    public async Task A_citation_is_found_by_the_notes_on_its_names_and_a_private_one_only_by_who_reads_it()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Seeded s = await SeedAsync(ct);
        await using KapwaApiFactory factory = s.Factory;
        using HttpClient editor = s.Editor;
        using HttpClient anonymous = s.Anonymous;
        using HttpClient admin = s.Admin;
        (_, User guestUser) = await TestTokens.MintAsync(factory, role: UserRole.Guest);
        using HttpClient guest = await WebTestClient.SignedInAsync(factory, guestUser.Id);
        (_, User writer) = await TestTokens.MintAsync(factory, role: UserRole.Editor);

        Guid open = Guid.Empty;
        Guid hidden = Guid.Empty;
        Guid weaver = Guid.Empty;
        await WriteAsync(async (writes, token) =>
        {
            Guid register = await writes.CreateSourceAsync(new("Confirmation register"), token);
            open = await writes.CreateCitationAsync(register, new CitationValues("no. 7", null, null, null), token);
            weaver = await writes.CreateCitationNameAsync(open, 0, "Juan Reyes", "Padrino, tejedor de Ávila", null, null, token);
            hidden = await writes.CreateCitationAsync(register, new CitationValues("no. 8", null, null, null, IsPrivate: true), token);
            await writes.CreateCitationNameAsync(hidden, 0, "Pedro Reyes", "Vecino de Ávila", null, null, token);
        });

        Func<HttpClient, string, CancellationToken, Task<Guid[]>>[] searches = [SearchAsync, BrowseAsync, AllAsync, ListAsync];
        foreach (Func<HttpClient, string, CancellationToken, Task<Guid[]>> find in searches)
        {
            Assert.Equal(Sorted(open, hidden), await find(editor, "AVILA", ct));
            Assert.Equal([open], await find(anonymous, "AVILA", ct));
            Assert.Equal([open], await find(guest, "AVILA", ct));
            Assert.Equal([hidden], await find(editor, "vecino", ct));
            Assert.Empty(await find(anonymous, "vecino", ct));
            Assert.Empty(await find(guest, "vecino", ct));
            Assert.Empty(await find(editor, "carpintero", ct));
        }

        await WriteAsync((writes, token) => writes.UpdateCitationNameAsync(weaver, "Juan Reyes", "Padrino, carpintero", null, token));

        foreach (Func<HttpClient, string, CancellationToken, Task<Guid[]>> find in searches)
        {
            Assert.Equal([open], await find(anonymous, "carpintero", ct));
            Assert.Empty(await find(editor, "tejedor", ct));
        }

        async Task WriteAsync(Func<TreeWrites, CancellationToken, Task> write)
        {
            await using AsyncServiceScope scope = factory.Services.CreateAsyncScope();
            await TestWrites.RunAsync(scope.ServiceProvider, new Actor(writer.Id, writer.UserName!, "test"), write, ct);
        }
    }
}
