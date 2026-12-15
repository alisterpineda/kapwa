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

public class LivingPeopleChartTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Charts_drop_a_hidden_person_and_every_branch_reached_only_through_them()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User editor) = await TestTokens.MintAsync(factory, role: UserRole.Editor);
        (_, User admin) = await TestTokens.MintAsync(factory, role: UserRole.Admin);
        using HttpClient editorWeb = await WebTestClient.SignedInAsync(factory, editor.Id);
        using HttpClient adminWeb = await WebTestClient.SignedInAsync(factory, admin.Id);
        using HttpClient anonymous = WebTestClient.Anonymous(factory);

        // G (died 1950) has a living child L and a deceased child D; L has a deceased infant I.
        // P (died 1990) has a deceased child C, whose only child is the living L2.
        Guid g, l, d, i, p, c, l2;
        await using (AsyncServiceScope scope = factory.Services.CreateAsyncScope())
        {
            IServiceProvider services = scope.ServiceProvider;
            Actor actor = new(editor.Id, editor.UserName!, "test");
            ConclusionService conclusions = services.GetRequiredService<ConclusionService>();
            g = await TestTrees.AddPersonAsync(services, actor, "Gregorio", "male", ct);
            l = (await conclusions.CreateAsync(
                actor,
                new NewConclusion("person", new NewPerson("Lita", "female", [new NewNamePart("given", "Lita")])),
                ct)).Id;
            d = await TestTrees.AddPersonAsync(services, actor, "Diego", "male", ct);
            i = await TestTrees.AddPersonAsync(services, actor, "Ines", "female", ct);
            p = await TestTrees.AddPersonAsync(services, actor, "Pablo", "male", ct);
            c = await TestTrees.AddPersonAsync(services, actor, "Carlos", "male", ct);
            l2 = (await conclusions.CreateAsync(
                actor,
                new NewConclusion("person", new NewPerson("Lara", "female", [new NewNamePart("given", "Lara")])),
                ct)).Id;
            await FactAsync(conclusions, actor, "death", "1950", g, ct);
            await FactAsync(conclusions, actor, "birth", "1960", l, ct, "child");
            await FactAsync(conclusions, actor, "death", "1999", d, ct);
            await FactAsync(conclusions, actor, "birth", "1985", i, ct, "child");
            await FactAsync(conclusions, actor, "death", "1985", i, ct);
            await FactAsync(conclusions, actor, "death", "1990", p, ct);
            await FactAsync(conclusions, actor, "death", "2010", c, ct);
            await FactAsync(conclusions, actor, "birth", "1990", l2, ct, "child");
            await TestWrites.RunAsync(
                services,
                actor,
                async (writes, token) =>
                {
                    await writes.CreateRelationshipAsync(g, l, Vocabulary.Birth, "proven", 0, null, token);
                    await writes.CreateRelationshipAsync(g, d, Vocabulary.Birth, "proven", 1, null, token);
                    await writes.CreateRelationshipAsync(l, i, Vocabulary.Birth, "proven", 0, null, token);
                    await writes.CreateRelationshipAsync(p, c, Vocabulary.Birth, "proven", 0, null, token);
                    await writes.CreateRelationshipAsync(c, l2, Vocabulary.Birth, "proven", 0, null, token);
                },
                ct);
        }

        Assert.Equal(HttpStatusCode.NoContent, (await WebTestClient.SendJsonAsync(adminWeb, HttpMethod.Put, "/api/admin/access", new { publicAccess = true }, ct)).StatusCode);
        await SetVisitorsAsync(adminWeb, Audience("hidden"), ct);

        // Hidden: the line through L is gone from the chart, and L has no pages of their own.
        string fromG = (await WebTestClient.GetOkAsync(anonymous, $"/api/persons/{g}/descendants?generations=2", ct)).GetRawText();
        Assert.Contains(d.ToString(), fromG);
        Assert.DoesNotContain(l.ToString(), fromG);
        Assert.DoesNotContain(i.ToString(), fromG);

        JsonElement beyond = await WebTestClient.GetOkAsync(anonymous, $"/api/persons/{p}/descendants", ct);
        Assert.False(ChildOf(beyond.GetProperty("root")).GetProperty("childrenBeyond").GetBoolean());
        JsonElement editorBeyond = await WebTestClient.GetOkAsync(editorWeb, $"/api/persons/{p}/descendants", ct);
        Assert.True(ChildOf(editorBeyond.GetProperty("root")).GetProperty("childrenBeyond").GetBoolean());

        JsonElement infant = await WebTestClient.GetOkAsync(anonymous, $"/api/persons/{i}", ct);
        Assert.Empty(infant.GetProperty("relationships").EnumerateArray());
        JsonElement infantPedigree = await WebTestClient.GetOkAsync(anonymous, $"/api/persons/{i}/pedigree", ct);
        Assert.Single(infantPedigree.GetProperty("slots").EnumerateArray());
        Assert.True((await WebTestClient.GetOkAsync(editorWeb, $"/api/persons/{i}/pedigree", ct)).GetProperty("slots").GetArrayLength() > 1);

        foreach (string url in new[] { $"/api/persons/{l}", $"/api/persons/{l}/pedigree", $"/api/persons/{l}/descendants" })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await anonymous.GetAsync(url, ct)).StatusCode);
        }

        // Masked with Relationships off: the same branches are cut, yet L still appears in lists.
        await SetVisitorsAsync(adminWeb, Audience("masked", relationships: false), ct);
        string maskedFromG = (await WebTestClient.GetOkAsync(anonymous, $"/api/persons/{g}/descendants?generations=2", ct)).GetRawText();
        Assert.Contains(d.ToString(), maskedFromG);
        Assert.DoesNotContain(l.ToString(), maskedFromG);
        Assert.DoesNotContain(i.ToString(), maskedFromG);
        Assert.Empty((await WebTestClient.GetOkAsync(anonymous, $"/api/persons/{i}", ct)).GetProperty("relationships").EnumerateArray());

        // L's own charts show L alone: neither G above nor I below.
        JsonElement ownPedigree = await WebTestClient.GetOkAsync(anonymous, $"/api/persons/{l}/pedigree", ct);
        JsonElement ownSlot = Assert.Single(ownPedigree.GetProperty("slots").EnumerateArray());
        Assert.Equal(0, ownSlot.GetProperty("moreParents").GetInt32());
        Assert.False(ownSlot.GetProperty("parentsBeyond").GetBoolean());
        JsonElement ownDescendants = await WebTestClient.GetOkAsync(anonymous, $"/api/persons/{l}/descendants", ct);
        Assert.Empty(ownDescendants.GetProperty("root").GetProperty("families").EnumerateArray());
        Assert.DoesNotContain(i.ToString(), ownDescendants.GetRawText());

        JsonElement listed = await WebTestClient.GetOkAsync(anonymous, "/api/persons", ct);
        Assert.Contains(listed.GetProperty("results").EnumerateArray(), h => h.GetProperty("id").GetGuid() == l);

        // Masked with Relationships on: L is a box named "Living", and I hangs under L.
        await SetVisitorsAsync(adminWeb, Audience("masked", relationships: true), ct);
        JsonElement linked = await WebTestClient.GetOkAsync(anonymous, $"/api/persons/{g}/descendants?generations=2", ct);
        JsonElement lita = linked.GetProperty("root").GetProperty("families").EnumerateArray()
            .SelectMany(f => f.GetProperty("children").EnumerateArray())
            .Single(box => box.GetProperty("person").GetProperty("personId").GetGuid() == l);
        Assert.Equal("Living", lita.GetProperty("person").GetProperty("untrusted").GetProperty("nameAsWritten").GetString());
        Assert.Equal(i, ChildOf(lita).GetProperty("person").GetProperty("personId").GetGuid());
    }

    // The only child in the only family of a chart box.
    private static JsonElement ChildOf(JsonElement box) =>
        Assert.Single(Assert.Single(box.GetProperty("families").EnumerateArray()).GetProperty("children").EnumerateArray());

    private static async Task FactAsync(ConclusionService conclusions, Actor actor, string type, string date, Guid person, CancellationToken ct, string role = "subject") =>
        await conclusions.CreateAsync(actor, new NewConclusion("fact", Fact: new NewFact(type, [new NewFactParticipant(person, role)], Date: date)), ct);
}
