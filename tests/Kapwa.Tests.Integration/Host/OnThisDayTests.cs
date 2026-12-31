using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Kapwa.Core;
using Kapwa.Core.Model;
using Kapwa.Core.Services;
using Kapwa.Tests.Integration.Support;

using Microsoft.Extensions.DependencyInjection;

using Xunit;

using static Kapwa.Tests.Integration.Support.LivingSettings;

namespace Kapwa.Tests.Integration.Host;

public class OnThisDayTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Events_of_the_day_are_listed_when_their_date_is_that_exact_day()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using TestInstance instance = await TestInstance.CreateAsync(postgres);
        Guid henry = await instance.PersonAsync("Henry Venthorpe", "male", ct);
        Guid edith = await instance.PersonAsync("Edith Pell", "female", ct);
        Guid walter = await instance.PersonAsync("Walter Venthorpe", "male", ct);
        Guid father = await instance.PersonAsync("John Venthorpe", "male", ct);
        Guid firstOfHenry;
        await using (AsyncServiceScope scope = instance.Factory.Services.CreateAsyncScope())
        {
            TestCreates creates = new(scope.ServiceProvider);
            Guid ashmere = (await creates.PlaceAsync(instance.Actor, new NewPlace("Ashmere"), ct)).PlaceId;

            async Task<Guid> Fact(string type, string date, Guid? place, params NewFactParticipant[] people) =>
                (await creates.FactAsync(instance.Actor, new NewFact(type, people, Date: date, PlaceId: place), ct)).FactId;

            await Fact("birth", "1901-01-01", null, new NewFactParticipant(walter, "child"));
            firstOfHenry = await Fact("birth", "1 Jan 1880", ashmere, new NewFactParticipant(henry, "child"));
            await TestWrites.RunAsync(
                scope.ServiceProvider,
                instance.Actor,
                async (writes, token) => await writes.CreateFactParticipantAsync(firstOfHenry, father, "parent", null, token),
                ct);
            await Fact("birth", "1880-01-01", null, new NewFactParticipant(henry, "child"));
            await Fact("marriage", "1 January 1896", null, new NewFactParticipant(henry, "spouse"), new NewFactParticipant(edith, "spouse"));
            foreach (string date in new[] { "1901", "1901-01", "Jan 1901", "abt 1 Jan 1901", "bet 1 Jan 1901 and 1 Jan 1902", "1901-01-02", "1901-02-01", "2026-01-01", "2027-01-01" })
            {
                await Fact("baptism", date, null, new NewFactParticipant(walter, "child"));
            }

            await Fact("residence", "1901-01-01", null, new NewFactParticipant(walter, "subject"));
        }

        JsonElement day = await DayAsync(instance.Editor, "2026-01-01", ct);
        JsonElement[] events = EventsOf(day);
        Assert.Equal(3, day.GetProperty("total").GetInt32());
        Assert.Equal(["birth", "marriage", "birth"], events.Select(e => e.GetProperty("type").GetString()));
        Assert.Equal(["1880-01-01", "1896-01-01", "1901-01-01"], events.Select(e => e.GetProperty("date").GetProperty("sortDate").GetString()));
        Assert.Equal([[henry], [henry, edith], [walter]], events.Select(PeopleOf));
        Assert.Equal(firstOfHenry, events[0].GetProperty("factId").GetGuid());
        Assert.Equal("Ashmere", events[0].GetProperty("place").GetProperty("name").GetString());
        Assert.Equal(JsonValueKind.Null, events[1].GetProperty("place").ValueKind);
        Assert.Equal(
            "Edith Pell", events[1].GetProperty("people")[1].GetProperty("untrusted").GetProperty("nameAsWritten").GetString());

        Assert.Equal(0, (await DayAsync(instance.Editor, "2026-01-03", ct)).GetProperty("total").GetInt32());
        foreach (string malformed in new[] { "yesterday", "2026-1-1", "2026-02-30", "01/01/2026", "" })
        {
            HttpResponseMessage refused = await instance.Editor.GetAsync($"/api/home/on-this-day?date={malformed}", ct);
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.Equal("invalid_value", (await refused.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
        }
    }

    [Fact]
    public async Task Without_a_date_it_is_the_servers_day_and_the_first_five_events_are_listed()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        TestClock clock = new() { UtcNow = new DateTimeOffset(2026, 3, 4, 23, 30, 0, TimeSpan.Zero) };
        await using KapwaApiFactory factory = new(connectionString) { Clock = clock };
        (_, User user) = await TestTokens.MintAsync(factory, role: UserRole.Editor);
        using HttpClient editor = await WebTestClient.SignedInAsync(factory, user.Id);
        await using (AsyncServiceScope scope = factory.Services.CreateAsyncScope())
        {
            Actor actor = new(user.Id, user.UserName!, "test");
            TestCreates creates = new(scope.ServiceProvider);
            for (int year = 1806; year >= 1800; year--)
            {
                Guid person = await TestTrees.AddPersonAsync(scope.ServiceProvider, actor, $"Born {year}", "male", ct);
                await creates.FactAsync(actor, new NewFact("birth", [new NewFactParticipant(person, "child")], Date: $"{year}-03-04"), ct);
            }
        }

        JsonElement day = await WebTestClient.GetOkAsync(editor, "/api/home/on-this-day", ct);
        Assert.Equal(7, day.GetProperty("total").GetInt32());
        Assert.Equal(
            ["1800-03-04", "1801-03-04", "1802-03-04", "1803-03-04", "1804-03-04"],
            EventsOf(day).Select(e => e.GetProperty("date").GetProperty("sortDate").GetString()));
    }

    [Fact]
    public async Task An_event_of_someone_masked_is_left_out_and_not_counted()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using TestInstance instance = await TestInstance.CreateAsync(postgres);
        Guid clara = await instance.PersonAsync("Clara Whitfield", "female", ct);
        Guid samuel = await instance.PersonAsync("Samuel Okafor", "male", ct);
        await using (AsyncServiceScope scope = instance.Factory.Services.CreateAsyncScope())
        {
            TestCreates creates = new(scope.ServiceProvider);
            await creates.FactAsync(instance.Actor, new NewFact("birth", [new NewFactParticipant(clara, "child")], Date: "1990-05-06"), ct);
            await creates.FactAsync(instance.Actor, new NewFact("death", [new NewFactParticipant(samuel, "subject")], Date: "2010-05-06"), ct);
            await creates.FactAsync(
                instance.Actor,
                new NewFact("marriage", [new NewFactParticipant(clara, "spouse"), new NewFactParticipant(samuel, "spouse")], Date: "2009-05-06"),
                ct);
        }

        Assert.Equal(
            HttpStatusCode.NoContent,
            (await PutLivingAsync(instance.Admin, Audience("masked"), Audience("masked"), ct)).StatusCode);

        JsonElement toEditor = await DayAsync(instance.Editor, "2026-05-06", ct);
        Assert.Equal(3, toEditor.GetProperty("total").GetInt32());
        Assert.Equal([[clara], [clara, samuel], [samuel]], EventsOf(toEditor).Select(PeopleOf));

        JsonElement toGuest = await DayAsync(instance.Guest, "2026-05-06", ct);
        Assert.Equal(1, toGuest.GetProperty("total").GetInt32());
        Assert.Equal([[samuel]], EventsOf(toGuest).Select(PeopleOf));
    }

    private static Task<JsonElement> DayAsync(HttpClient web, string date, CancellationToken ct) =>
        WebTestClient.GetOkAsync(web, $"/api/home/on-this-day?date={date}", ct);

    private static JsonElement[] EventsOf(JsonElement day) => [.. day.GetProperty("events").EnumerateArray()];

    private static Guid[] PeopleOf(JsonElement dayEvent) =>
        [.. dayEvent.GetProperty("people").EnumerateArray().Select(p => p.GetProperty("personId").GetGuid())];
}
