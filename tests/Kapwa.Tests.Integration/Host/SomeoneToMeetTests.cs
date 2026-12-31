using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Kapwa.Core.Services;
using Kapwa.Tests.Integration.Support;

using Microsoft.Extensions.DependencyInjection;

using Xunit;

using static Kapwa.Tests.Integration.Support.LivingSettings;
using static Kapwa.Tests.Integration.Support.SelfChoice;

namespace Kapwa.Tests.Integration.Host;

public class SomeoneToMeetTests(PostgresFixture postgres)
{
    private static readonly DateOnly FirstDay = new(2026, 12, 30);

    [Fact]
    public async Task A_different_deceased_person_is_met_each_day()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using TestInstance instance = await TestInstance.CreateAsync(postgres);
        Assert.Null(await MetAsync(instance.Editor, FirstDay, ct));

        Guid henry = await instance.PersonAsync("Henry Venthorpe", "male", ct);
        Guid edith = await instance.PersonAsync("Edith Pell", "female", ct);
        Guid samuel = await instance.PersonAsync("Samuel Okafor", "male", ct);
        Guid blank = await instance.PersonAsync("Thomas Venthorpe", "male", ct);
        Guid clara = await instance.PersonAsync("Clara Okafor", "female", ct);
        string lastYear = DateTime.UtcNow.AddYears(-1).Year.ToString(System.Globalization.CultureInfo.InvariantCulture);
        await using (AsyncServiceScope scope = instance.Factory.Services.CreateAsyncScope())
        {
            TestCreates creates = new(scope.ServiceProvider);
            async Task Fact(Guid person, string type, string role, string date) =>
                await creates.FactAsync(instance.Actor, new NewFact(type, [new NewFactParticipant(person, role)], Date: date), ct);

            await Fact(henry, "birth", "child", "1871");
            await Fact(edith, "burial", "subject", "1951");
            await Fact(samuel, "death", "subject", lastYear);
            await Fact(clara, "birth", "child", "1990");

            // Known to have died from the occupation alone, which says nothing to introduce someone by.
            await Fact(blank, "occupation", "subject", "1850");
            await creates.RelationshipAsync(instance.Actor, new NewRelationship(samuel, clara), ct);
        }

        JsonElement status = await WebTestClient.GetOkAsync(instance.Editor, $"/api/persons/{blank}", ct);
        Assert.Equal("deceased", status.GetProperty("lifeStatus").GetProperty("status").GetString());

        Guid?[] met = await MetOverAsync(instance.Editor, 3, ct);
        Assert.Equivalent(new Guid?[] { henry, edith, samuel }, met, strict: true);
        Assert.Equal(met[0], await MetAsync(instance.Editor, FirstDay, ct));
        Assert.Equal(met[0], await MetAsync(instance.Editor, FirstDay.AddDays(3), ct));

        Assert.Equal(
            HttpStatusCode.NoContent,
            (await PutLivingAsync(instance.Admin, Audience("masked"), Audience("masked"), ct, recentDeathYears: 20)).StatusCode);
        Assert.Equivalent(new Guid?[] { henry, edith }, (await MetOverAsync(instance.Guest, 5, ct)).Distinct().ToArray(), strict: true);

        // Whoever said who they are meets their ancestors, or anyone when none of those can be introduced to them.
        foreach (HttpClient web in new[] { instance.Editor, instance.Guest })
        {
            Assert.Equal(HttpStatusCode.NoContent, (await ChooseAsync(web, clara, ct)).StatusCode);
        }

        Assert.All(await MetOverAsync(instance.Editor, 5, ct), person => Assert.Equal(samuel, person));
        Assert.Equivalent(new Guid?[] { henry, edith }, (await MetOverAsync(instance.Guest, 5, ct)).Distinct().ToArray(), strict: true);

        // Nobody is introduced to themselves.
        Assert.Equal(HttpStatusCode.NoContent, (await ChooseAsync(instance.Editor, henry, ct)).StatusCode);
        Assert.Equivalent(new Guid?[] { edith, samuel }, await MetOverAsync(instance.Editor, 2, ct), strict: true);
    }

    [Fact]
    public async Task The_date_is_checked_and_a_shared_password_sends_who_the_reader_is()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using TestInstance instance = await TestInstance.CreateAsync(postgres);
        Guid henry = await instance.PersonAsync("Henry Venthorpe", "male", ct);
        Guid edith = await instance.PersonAsync("Edith Pell", "female", ct);
        Guid walter = await instance.PersonAsync("Walter Venthorpe", "male", ct);
        await using (AsyncServiceScope scope = instance.Factory.Services.CreateAsyncScope())
        {
            TestCreates creates = new(scope.ServiceProvider);
            foreach (Guid person in new[] { henry, edith })
            {
                await creates.FactAsync(instance.Actor, new NewFact("death", [new NewFactParticipant(person, "subject")], Date: "1949"), ct);
            }

            await creates.RelationshipAsync(instance.Actor, new NewRelationship(edith, walter), ct);
        }

        HttpResponseMessage refused = await instance.Editor.GetAsync("/api/home/someone?date=tomorrow", ct);
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Equal("invalid_value", (await refused.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());

        using HttpClient relative = await SharedPasswords.SignedInAsync(instance, "viewer", ct);
        Assert.Equivalent(new Guid?[] { henry, edith }, await MetOverAsync(relative, 2, ct), strict: true);
        Assert.All(await MetOverAsync(relative, 2, ct, $"&personId={walter}"), person => Assert.Equal(edith, person));
    }

    private static async Task<Guid?[]> MetOverAsync(HttpClient web, int days, CancellationToken ct, string query = "")
    {
        Guid?[] met = new Guid?[days];
        for (int i = 0; i < days; i++)
        {
            met[i] = await MetAsync(web, FirstDay.AddDays(i), ct, query);
        }

        return met;
    }

    private static async Task<Guid?> MetAsync(HttpClient web, DateOnly day, CancellationToken ct, string query = "")
    {
        JsonElement person = (await WebTestClient.GetOkAsync(web, $"/api/home/someone?date={day:yyyy-MM-dd}{query}", ct)).GetProperty("personId");
        return person.ValueKind == JsonValueKind.Null ? null : person.GetGuid();
    }
}
