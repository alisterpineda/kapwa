using System.Net;
using System.Text.Json;

using Kapwa.Core;
using Kapwa.Core.Model;
using Kapwa.Core.Services;

using Microsoft.Extensions.DependencyInjection;

using Xunit;

using static Kapwa.Tests.Integration.Support.LivingSettings;

namespace Kapwa.Tests.Integration.Host;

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
            TestCreates creates = new(services);
            g = await TestTrees.AddPersonAsync(services, actor, "Gregorio", "male", ct);
            l = (await creates.PersonAsync(
                actor,
                new NewPerson("Lita", "female", [new NewNamePart("given", "Lita")]),
                ct)).PersonId;
            d = await TestTrees.AddPersonAsync(services, actor, "Diego", "male", ct);
            i = await TestTrees.AddPersonAsync(services, actor, "Ines", "female", ct);
            p = await TestTrees.AddPersonAsync(services, actor, "Pablo", "male", ct);
            c = await TestTrees.AddPersonAsync(services, actor, "Carlos", "male", ct);
            l2 = (await creates.PersonAsync(
                actor,
                new NewPerson("Lara", "female", [new NewNamePart("given", "Lara")]),
                ct)).PersonId;
            await FactAsync(creates, actor, "death", "1950", g, ct);
            await FactAsync(creates, actor, "birth", "1960", l, ct, "child");
            await FactAsync(creates, actor, "death", "1999", d, ct);
            await FactAsync(creates, actor, "birth", "1985", i, ct, "child");
            await FactAsync(creates, actor, "death", "1985", i, ct);
            await FactAsync(creates, actor, "death", "1990", p, ct);
            await FactAsync(creates, actor, "death", "2010", c, ct);
            await FactAsync(creates, actor, "birth", "1990", l2, ct, "child");
            await TestWrites.RunAsync(
                services,
                actor,
                async (writes, token) =>
                {
                    await writes.CreateRelationshipAsync(g, l, Vocabulary.Birth, null, 0, null, token);
                    await writes.CreateRelationshipAsync(g, d, Vocabulary.Birth, null, 1, null, token);
                    await writes.CreateRelationshipAsync(l, i, Vocabulary.Birth, null, 0, null, token);
                    await writes.CreateRelationshipAsync(p, c, Vocabulary.Birth, null, 0, null, token);
                    await writes.CreateRelationshipAsync(c, l2, Vocabulary.Birth, null, 0, null, token);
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

        // D's sister L is no sibling in the tree, by the list or by the count on D's slot.
        Assert.DoesNotContain(l.ToString(), (await WebTestClient.GetOkAsync(anonymous, $"/api/persons/{d}/tree-siblings", ct)).GetRawText());
        Assert.Equal(0, (await WebTestClient.GetOkAsync(anonymous, $"/api/persons/{d}/pedigree", ct)).GetProperty("slots")[0].GetProperty("siblings").GetInt32());
        Assert.Contains(l.ToString(), (await WebTestClient.GetOkAsync(editorWeb, $"/api/persons/{d}/tree-siblings", ct)).GetRawText());
        Assert.Equal(1, (await WebTestClient.GetOkAsync(editorWeb, $"/api/persons/{d}/pedigree", ct)).GetProperty("slots")[0].GetProperty("siblings").GetInt32());

        foreach (string url in new[] { $"/api/persons/{l}", $"/api/persons/{l}/pedigree", $"/api/persons/{l}/descendants", $"/api/persons/{l}/tree-siblings" })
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
        Assert.DoesNotContain(l.ToString(), (await WebTestClient.GetOkAsync(anonymous, $"/api/persons/{d}/tree-siblings", ct)).GetRawText());
        Assert.Single((await WebTestClient.GetOkAsync(anonymous, $"/api/persons/{l}/tree-siblings", ct)).GetProperty("children").EnumerateArray());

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
        JsonElement sister = (await WebTestClient.GetOkAsync(anonymous, $"/api/persons/{d}/tree-siblings", ct)).GetProperty("children").EnumerateArray()
            .Single(child => child.GetProperty("personId").GetGuid() == l);
        Assert.Equal("Living", sister.GetProperty("untrusted").GetProperty("nameAsWritten").GetString());
    }

    [Fact]
    public async Task A_viewer_sees_a_masked_spouses_couple_marks_without_date_or_kind()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User admin) = await TestTokens.MintAsync(factory, role: UserRole.Admin);
        (_, User viewer) = await TestTokens.MintAsync(factory, role: UserRole.Viewer);
        using HttpClient adminWeb = await WebTestClient.SignedInAsync(factory, admin.Id);
        using HttpClient viewerWeb = await WebTestClient.SignedInAsync(factory, viewer.Id);

        // Pedro died in 2010; Ana, born 1960, is living. They married in 1985 and had no children.
        Guid pedro;
        Guid ana;
        await using (AsyncServiceScope scope = factory.Services.CreateAsyncScope())
        {
            IServiceProvider services = scope.ServiceProvider;
            Actor actor = new(admin.Id, admin.UserName!, "test");
            TestCreates creates = new(services);
            pedro = await TestTrees.AddPersonAsync(services, actor, "Pedro Reyes", "male", ct);
            ana = (await creates.PersonAsync(
                actor,
                new NewPerson("Ana Cruz", "female", [new NewNamePart("given", "Ana"), new NewNamePart("paternal_surname", "Cruz")]),
                ct)).PersonId;
            await FactAsync(creates, actor, "death", "2010", pedro, ct);
            await FactAsync(creates, actor, "birth", "1960", ana, ct, "child");
            await creates.FactAsync(
                actor,
                new NewFact("marriage", [new NewFactParticipant(pedro, "spouse"), new NewFactParticipant(ana, "spouse")], "civil", "1985"),
                ct);
        }

        // Masked to viewers with Facts off: the couple stays, with its marriage mark and no date or kind.
        Assert.Equal(HttpStatusCode.NoContent, (await PutLivingAsync(adminWeb, Audience("masked"), Audience("masked"), ct)).StatusCode);
        string url = $"/api/persons/{pedro}/descendants";
        JsonElement masked = Assert.Single((await WebTestClient.GetOkAsync(viewerWeb, url, ct)).GetProperty("root").GetProperty("families").EnumerateArray());
        Assert.Equal("couple", masked.GetProperty("kind").GetString());
        Assert.Equal(ana, Assert.Single(masked.GetProperty("coParents").EnumerateArray()).GetProperty("personId").GetGuid());
        Assert.Equal("spouse", masked.GetProperty("couple").GetProperty("relation").GetString());
        JsonElement maskedMark = Assert.Single(masked.GetProperty("couple").GetProperty("marks").EnumerateArray());
        Assert.Equal("marriage", maskedMark.GetProperty("type").GetString());
        Assert.Equal(JsonValueKind.Null, maskedMark.GetProperty("date").ValueKind);
        Assert.Equal(JsonValueKind.Null, maskedMark.GetProperty("untrusted").GetProperty("kind").ValueKind);

        // The admin sees the date and the kind.
        JsonElement full = Assert.Single((await WebTestClient.GetOkAsync(adminWeb, url, ct)).GetProperty("root").GetProperty("families").EnumerateArray());
        JsonElement fullMark = Assert.Single(full.GetProperty("couple").GetProperty("marks").EnumerateArray());
        Assert.Equal("1985", fullMark.GetProperty("date").GetProperty("normalized").GetString());
        Assert.Equal("civil", fullMark.GetProperty("untrusted").GetProperty("kind").GetString());
    }

    [Fact]
    public async Task A_viewer_sees_no_marks_on_a_couple_of_two_masked_people_and_no_such_couple_without_children()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User admin) = await TestTokens.MintAsync(factory, role: UserRole.Admin);
        (_, User viewer) = await TestTokens.MintAsync(factory, role: UserRole.Viewer);
        using HttpClient adminWeb = await WebTestClient.SignedInAsync(factory, admin.Id);
        using HttpClient viewerWeb = await WebTestClient.SignedInAsync(factory, viewer.Id);

        // Pedro died in 2010; his daughter Ana, born 1960, Bob, born 1958, and Dan, born 1965, are living. Ana married Bob
        // in 1985 and divorced him in 2001, with no children; she married Dan in 2003, and their daughter Carla was born in 2005.
        Guid pedro;
        Guid ana;
        Guid dan;
        Guid carla;
        await using (AsyncServiceScope scope = factory.Services.CreateAsyncScope())
        {
            IServiceProvider services = scope.ServiceProvider;
            Actor actor = new(admin.Id, admin.UserName!, "test");
            TestCreates creates = new(services);
            pedro = await TestTrees.AddPersonAsync(services, actor, "Pedro Reyes", "male", ct);
            ana = (await creates.PersonAsync(
                actor,
                new NewPerson("Ana Reyes", "female", [new NewNamePart("given", "Ana"), new NewNamePart("paternal_surname", "Reyes")]),
                ct)).PersonId;
            Guid bob = (await creates.PersonAsync(
                actor,
                new NewPerson("Bob Cruz", "male", [new NewNamePart("given", "Bob"), new NewNamePart("paternal_surname", "Cruz")]),
                ct)).PersonId;
            dan = (await creates.PersonAsync(
                actor,
                new NewPerson("Dan Santos", "male", [new NewNamePart("given", "Dan"), new NewNamePart("paternal_surname", "Santos")]),
                ct)).PersonId;
            carla = (await creates.PersonAsync(
                actor,
                new NewPerson("Carla Santos", "female", [new NewNamePart("given", "Carla"), new NewNamePart("paternal_surname", "Santos")]),
                ct)).PersonId;
            await FactAsync(creates, actor, "death", "2010", pedro, ct);
            await FactAsync(creates, actor, "birth", "1960", ana, ct, "child");
            await FactAsync(creates, actor, "birth", "1958", bob, ct, "child");
            await FactAsync(creates, actor, "birth", "1965", dan, ct, "child");
            await FactAsync(creates, actor, "birth", "2005", carla, ct, "child");
            await creates.FactAsync(actor, new NewFact("marriage", [new NewFactParticipant(ana, "spouse"), new NewFactParticipant(bob, "spouse")], Date: "1985"), ct);
            await creates.FactAsync(actor, new NewFact("divorce", [new NewFactParticipant(ana, "spouse"), new NewFactParticipant(bob, "spouse")], Date: "2001"), ct);
            await creates.FactAsync(actor, new NewFact("marriage", [new NewFactParticipant(ana, "spouse"), new NewFactParticipant(dan, "spouse")], Date: "2003"), ct);
            await TestWrites.RunAsync(
                services,
                actor,
                async (writes, token) =>
                {
                    await writes.CreateRelationshipAsync(pedro, ana, Vocabulary.Birth, null, 0, null, token);
                    await writes.CreateRelationshipAsync(ana, carla, Vocabulary.Birth, null, 0, null, token);
                    await writes.CreateRelationshipAsync(dan, carla, Vocabulary.Birth, null, 0, null, token);
                },
                ct);
        }

        // Masked to viewers with Facts off: Ana's couple with Dan keeps its family, its relation and Carla, and shows no mark
        // at all; her couple with Bob, which has no children, is left out, as her page leaves it out.
        Assert.Equal(HttpStatusCode.NoContent, (await PutLivingAsync(adminWeb, Audience("masked"), Audience("masked"), ct)).StatusCode);
        string url = $"/api/persons/{pedro}/descendants?generations=2";
        JsonElement masked = Assert.Single(ChildOf((await WebTestClient.GetOkAsync(viewerWeb, url, ct)).GetProperty("root")).GetProperty("families").EnumerateArray());
        Assert.Equal("couple", masked.GetProperty("kind").GetString());
        Assert.Equal(dan, Assert.Single(masked.GetProperty("coParents").EnumerateArray()).GetProperty("personId").GetGuid());
        Assert.Equal("spouse", masked.GetProperty("couple").GetProperty("relation").GetString());
        Assert.Empty(masked.GetProperty("couple").GetProperty("marks").EnumerateArray());
        Assert.Equal(carla, Assert.Single(masked.GetProperty("children").EnumerateArray()).GetProperty("person").GetProperty("personId").GetGuid());

        // The admin sees both couples, with their marks.
        JsonElement fullAna = ChildOf((await WebTestClient.GetOkAsync(adminWeb, url, ct)).GetProperty("root"));
        Assert.Equal(ana, fullAna.GetProperty("person").GetProperty("personId").GetGuid());
        Assert.Equal(
            ["marriage,divorce", "marriage"],
            fullAna.GetProperty("families").EnumerateArray()
                .Select(f => string.Join(',', f.GetProperty("couple").GetProperty("marks").EnumerateArray().Select(m => m.GetProperty("type").GetString())))
                .ToArray());
    }

    // The only child in the only family of a chart box.
    private static JsonElement ChildOf(JsonElement box) =>
        Assert.Single(Assert.Single(box.GetProperty("families").EnumerateArray()).GetProperty("children").EnumerateArray());

    private static async Task FactAsync(TestCreates creates, Actor actor, string type, string date, Guid person, CancellationToken ct, string role = "subject") =>
        await creates.FactAsync(actor, new NewFact(type, [new NewFactParticipant(person, role)], Date: date), ct);
}
