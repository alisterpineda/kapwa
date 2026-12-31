using System.Net;
using System.Text.Json;

using Kapwa.Core.Services;
using Kapwa.Core.Writes;
using Kapwa.Tests.Integration.Support;

using Microsoft.Extensions.DependencyInjection;

using Xunit;

using static Kapwa.Tests.Integration.Support.LivingSettings;

namespace Kapwa.Tests.Integration.Host;

public class HomeMemoTests(PostgresFixture postgres)
{
    [Fact]
    public async Task An_open_memo_names_the_people_it_links_to_as_the_reader_may_see_them()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using TestInstance instance = await TestInstance.CreateAsync(postgres);
        Guid living;
        Guid dead;
        await using (AsyncServiceScope scope = instance.Factory.Services.CreateAsyncScope())
        {
            TestCreates creates = new(scope.ServiceProvider);
            living = (await creates.PersonAsync(
                instance.Actor, new NewPerson("Maria Santos", "female", [new NewNamePart("given", "Maria"), new NewNamePart("surname", "Santos")]), ct)).PersonId;
            dead = (await creates.PersonAsync(instance.Actor, new NewPerson("Jose Santos", "male"), ct)).PersonId;
            await creates.FactAsync(instance.Actor, new NewFact("birth", [new NewFactParticipant(living, "child")], Date: "1975"), ct);
            await creates.FactAsync(instance.Actor, new NewFact("death", [new NewFactParticipant(dead, "subject")], Date: "1990"), ct);
        }

        Assert.Equal(
            HttpStatusCode.NoContent,
            (await PutLivingAsync(instance.Admin, Audience("masked"), Audience("masked"), ct)).StatusCode);
        await WebTestClient.CreateAsync(
            instance.Editor,
            "/api/memos",
            new { title = "Where did they live?", state = "open", links = new object[] { new { personId = dead }, new { personId = living } } },
            ct);
        await WebTestClient.CreateAsync(instance.Editor, "/api/memos", new { title = "About nobody", state = "open" }, ct);

        JsonElement[] toEditor = await PeopleAsync(instance.Editor, ct);
        Assert.Equal([dead, living], toEditor.Select(p => p.GetProperty("personId").GetGuid()));
        Assert.Equal(["Jose Santos", "Maria Santos"], toEditor.Select(NameOf));
        Assert.Equal("1975", toEditor[1].GetProperty("life").GetProperty("birth").GetProperty("normalized").GetString());

        JsonElement[] toGuest = await PeopleAsync(instance.Guest, ct);
        Assert.Equal(["Jose Santos", "Living Santos"], toGuest.Select(NameOf));
        Assert.Equal("1990", toGuest[0].GetProperty("life").GetProperty("death").GetProperty("normalized").GetString());
        Assert.Equal(JsonValueKind.Null, toGuest[1].GetProperty("life").ValueKind);
    }

    // The people of the first memo made, the second in the list, after checking that the other has none.
    private static async Task<JsonElement[]> PeopleAsync(HttpClient web, CancellationToken ct)
    {
        JsonElement[][] people =
        [
            .. (await WebTestClient.GetOkAsync(web, "/api/memos/list?state=open", ct)).GetProperty("results")
                .EnumerateArray().Select(m => m.GetProperty("people").EnumerateArray().ToArray()),
        ];
        Assert.Equal(2, people.Length);
        Assert.Empty(people[0]);
        return people[1];
    }

    private static string? NameOf(JsonElement person) => person.GetProperty("untrusted").GetProperty("nameAsWritten").GetString();
}
