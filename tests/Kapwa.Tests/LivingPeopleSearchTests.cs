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

public class LivingPeopleSearchTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Search_finds_a_masked_person_only_by_their_shown_name_and_sorts_them_by_it()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User editor) = await TestTokens.MintAsync(factory, role: UserRole.Editor);
        (_, User admin) = await TestTokens.MintAsync(factory, role: UserRole.Admin);
        using HttpClient editorWeb = await WebTestClient.SignedInAsync(factory, editor.Id);
        using HttpClient adminWeb = await WebTestClient.SignedInAsync(factory, admin.Id);
        using HttpClient anonymous = WebTestClient.Anonymous(factory);

        // Al is deceased; Ana is living and a citation names her as "Anita Reyes".
        Guid al;
        Guid ana;
        await using (AsyncServiceScope scope = factory.Services.CreateAsyncScope())
        {
            IServiceProvider services = scope.ServiceProvider;
            Actor actor = new(editor.Id, editor.UserName!, "test");
            ConclusionService conclusions = services.GetRequiredService<ConclusionService>();
            al = (await conclusions.CreateAsync(
                actor,
                new NewConclusion("person", new NewPerson("Al Reyes", "male", [new NewNamePart("given", "Al"), new NewNamePart("paternal_surname", "Reyes")])),
                ct)).Id;
            await conclusions.CreateAsync(actor, new NewConclusion("fact", Fact: new NewFact("death", [new NewFactParticipant(al, "subject")], Date: "1990")), ct);
            ana = (await conclusions.CreateAsync(
                actor,
                new NewConclusion("person", new NewPerson("Ana Reyes", "female", [new NewNamePart("given", "Ana"), new NewNamePart("paternal_surname", "Reyes")])),
                ct)).Id;
            await conclusions.CreateAsync(actor, new NewConclusion("fact", Fact: new NewFact("birth", [new NewFactParticipant(ana, "child")], Date: "1990")), ct);
            await TestWrites.RunAsync(
                services,
                actor,
                async (writes, token) =>
                {
                    Guid source = await writes.CreateSourceAsync("Baptism register", null, null, null, token);
                    Guid citation = await writes.CreateCitationAsync(source, "p. 4", null, null, token);
                    await writes.CreateCitationNameAsync(citation, 0, "Anita Reyes", null, ana, token);
                },
                ct);
        }

        Assert.Equal(HttpStatusCode.NoContent, (await WebTestClient.SendJsonAsync(adminWeb, HttpMethod.Put, "/api/admin/access", new { publicAccess = true }, ct)).StatusCode);
        await SetVisitorsAsync(adminWeb, Audience("masked", givenName: "initial"), ct);

        Assert.Empty(await ResultsAsync(anonymous, "/api/search?q=ana", ct));
        Assert.Empty(await ResultsAsync(anonymous, "/api/search?q=anita", ct));
        List<JsonElement> reyes = await ResultsAsync(anonymous, "/api/search?q=reyes", ct);
        Assert.Equal([ana, al], reyes.Select(h => h.GetProperty("id").GetGuid()));
        Assert.Equal("A. Reyes", reyes[0].GetProperty("untrusted").GetProperty("nameAsWritten").GetString());
        Assert.Equal("Al Reyes", reyes[1].GetProperty("untrusted").GetProperty("nameAsWritten").GetString());
        Assert.Equal(ana, Assert.Single(await ResultsAsync(anonymous, "/api/search?q=a.%20reyes", ct)).GetProperty("id").GetGuid());

        // Hidden people count toward neither the limit nor the truncated flag.
        await SetVisitorsAsync(adminWeb, Audience("hidden"), ct);
        JsonElement limited = await WebTestClient.GetOkAsync(anonymous, "/api/search?q=reyes&limit=1", ct);
        Assert.Equal(al, Assert.Single(limited.GetProperty("results").EnumerateArray()).GetProperty("id").GetGuid());
        Assert.False(limited.GetProperty("truncated").GetBoolean());

        // The newest person is hidden, and the recent list still holds one and is not truncated.
        JsonElement recent = await WebTestClient.GetOkAsync(anonymous, "/api/persons?limit=1", ct);
        Assert.Equal(al, Assert.Single(recent.GetProperty("results").EnumerateArray()).GetProperty("id").GetGuid());
        Assert.False(recent.GetProperty("truncated").GetBoolean());

        // An editor finds her by her full name.
        Assert.Equal(ana, Assert.Single(await ResultsAsync(editorWeb, "/api/search?q=ana", ct)).GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task Masked_people_join_search_results_in_the_order_the_database_gives_the_others()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User editor) = await TestTokens.MintAsync(factory, role: UserRole.Editor);
        (_, User admin) = await TestTokens.MintAsync(factory, role: UserRole.Admin);
        using HttpClient editorWeb = await WebTestClient.SignedInAsync(factory, editor.Id);
        using HttpClient adminWeb = await WebTestClient.SignedInAsync(factory, admin.Id);
        using HttpClient anonymous = WebTestClient.Anonymous(factory);

        // The sort keys "reyes, al" and "reyesa, bo" order one way by code point and the other way under a
        // language collation, which sets the comma aside; Ana is living, so she is masked and found by her shown name.
        Guid ana;
        await using (AsyncServiceScope scope = factory.Services.CreateAsyncScope())
        {
            IServiceProvider services = scope.ServiceProvider;
            Actor actor = new(editor.Id, editor.UserName!, "test");
            ConclusionService conclusions = services.GetRequiredService<ConclusionService>();
            foreach ((string given, string surname) in new[] { ("Al", "Reyes"), ("Bo", "Reyesa") })
            {
                Guid id = (await conclusions.CreateAsync(
                    actor,
                    new NewConclusion("person", new NewPerson($"{given} {surname}", "male", [new NewNamePart("given", given), new NewNamePart("paternal_surname", surname)])),
                    ct)).Id;
                await conclusions.CreateAsync(actor, new NewConclusion("fact", Fact: new NewFact("death", [new NewFactParticipant(id, "subject")], Date: "1990")), ct);
            }

            ana = (await conclusions.CreateAsync(
                actor,
                new NewConclusion("person", new NewPerson("Ana Reyes", "female", [new NewNamePart("given", "Ana"), new NewNamePart("paternal_surname", "Reyes")])),
                ct)).Id;
        }

        Assert.Equal(HttpStatusCode.NoContent, (await WebTestClient.SendJsonAsync(adminWeb, HttpMethod.Put, "/api/admin/access", new { publicAccess = true }, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await PutLivingAsync(adminWeb, Audience("masked", givenName: "initial"), Audience("visible"), ct)).StatusCode);

        List<Guid> editorOrder = [.. (await ResultsAsync(editorWeb, "/api/search?q=reyes", ct)).Select(h => h.GetProperty("id").GetGuid())];
        List<Guid> visitorOrder = [.. (await ResultsAsync(anonymous, "/api/search?q=reyes", ct)).Select(h => h.GetProperty("id").GetGuid())];
        Assert.Contains(ana, visitorOrder);
        Assert.Equal(editorOrder.Where(id => id != ana), visitorOrder.Where(id => id != ana));
    }

    private static async Task<List<JsonElement>> ResultsAsync(HttpClient web, string url, CancellationToken ct) =>
        [.. (await WebTestClient.GetOkAsync(web, url, ct)).GetProperty("results").EnumerateArray()];
}
