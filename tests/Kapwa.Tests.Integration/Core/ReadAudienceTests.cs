using Kapwa.Core;
using Kapwa.Core.Model;
using Kapwa.Core.Reads;
using Kapwa.Core.Services;
using Kapwa.Core.Settings;

using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Kapwa.Tests.Integration.Core;

public class ReadAudienceTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Rules_follow_the_audience_s_level_and_leave_the_dead_alone()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using ServiceProvider provider = TestServices.Build(database.ConnectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        IServiceProvider services = scope.ServiceProvider;
        Actor editor = await TestActors.CreateAsync(services, "audience-editor", ct);

        Guid ana = (await new TestCreates(services).PersonAsync(
            editor,
            new NewPerson("Ana Reyes", "female", [new("given", "Ana"), new("paternal_surname", "Reyes")]),
            ct)).PersonId;
        Guid dead = await TestTrees.AddPersonAsync(services, editor, "Old Person", "male", ct);
        await TestWrites.RunAsync(
            services,
            editor,
            async (writes, token) =>
            {
                Guid fact = await writes.CreateFactAsync("death", null, null, "1990", null, 0, null, token);
                await writes.CreateFactParticipantAsync(fact, dead, "subject", null, token);
            },
            ct);

        ReadAudience audience = services.GetRequiredService<ReadAudience>();
        Actor anonymous = Actor.Public;
        Actor guest = new(Guid.NewGuid(), "guest", "web") { Audience = Audience.Guest };

        AudienceRules full = await audience.ForAsync(editor, ct);
        Assert.False(full.Masks);
        Assert.False(full.IsMasked(ana));

        // The defaults: guests and the public see living people masked as their surname with relationships, and only guests
        // are given source files.
        AudienceRules guests = await audience.ForAsync(guest, ct);
        Assert.True(guests.Masks);
        Assert.True(guests.IsMasked(ana));
        Assert.False(guests.IsMasked(dead));
        Assert.True(guests.ShowsSourceFiles);
        Assert.False(guests.ShowsMemos);

        AudienceRules publicRules = await audience.ForAsync(anonymous, ct);
        Assert.True(publicRules.IsMasked(ana));
        Assert.False(publicRules.IsMasked(dead));
        Assert.False(publicRules.ShowsSourceFiles);
        Assert.False(publicRules.ShowsMemos);
        Assert.Equal("Living Reyes", publicRules.MaskedName(ana)!.Display);
        Assert.Equal("reyes", publicRules.MaskedName(ana)!.SortKey);
        Assert.Null(publicRules.MaskedName(dead));
        Assert.Same(publicRules.MaskedName(ana), (await audience.ForAsync(anonymous, ct)).MaskedName(ana));

        // A stored level that is not "visible" masks, whatever it says.
        InstanceSettings settings = services.GetRequiredService<InstanceSettings>();
        AccessSettings access = await settings.GetAsync<AccessSettings>(ct);
        access.Guests = new AudienceSettings { Level = "secret" };
        await settings.SetAsync(editor, access, ct);

        // A fresh scope reads the new settings; the first scope kept the rules it loaded.
        await using AsyncServiceScope next = provider.CreateAsyncScope();
        AudienceRules unknown = await next.ServiceProvider.GetRequiredService<ReadAudience>().ForAsync(guest, ct);
        Assert.True(unknown.IsMasked(ana));
        Assert.False(unknown.IsMasked(dead));
        Assert.Equal("Living Reyes", unknown.MaskedName(ana)!.Display);
    }

    [Fact]
    public async Task With_recent_death_years_set_the_recently_dead_are_masked_as_the_living_are()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        TestClock clock = new() { UtcNow = new DateTimeOffset(2026, 12, 15, 0, 0, 0, TimeSpan.Zero) };
        await using ServiceProvider provider = TestServices.Build(database.ConnectionString, s => s.AddSingleton<TimeProvider>(clock));
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        IServiceProvider services = scope.ServiceProvider;
        Actor editor = await TestActors.CreateAsync(services, "recent-death-editor", ct);

        Dictionary<string, Guid> people = [];
        foreach (string name in new[]
        {
            "Death 2010", "Death 1990", "Two deaths", "Death between", "Burial 2015", "Burial 1990", "Birth 1950", "Birth 1900",
            "Nothing else", "Death after", "Burial only", "Living",
        })
        {
            people[name] = await TestTrees.AddPersonAsync(services, editor, name, "male", ct);
        }

        await TestWrites.RunAsync(
            services,
            editor,
            async (writes, token) =>
            {
                async Task Add(string person, string type, string? date, string role = "subject")
                {
                    Guid fact = await writes.CreateFactAsync(type, null, null, date, null, 0, null, token);
                    await writes.CreateFactParticipantAsync(fact, people[person], role, null, token);
                }

                await Add("Death 2010", "death", "2010");
                await Add("Death 1990", "death", "1990");
                await Add("Two deaths", "death", "1990");
                await Add("Two deaths", "death", "2010");
                await Add("Death between", "death", "between 1995 and 2005");
                await Add("Burial 2015", "death", null);
                await Add("Burial 2015", "burial", "2015");
                await Add("Burial 1990", "death", null);
                await Add("Burial 1990", "burial", "1990");
                await Add("Birth 1950", "death", null);
                await Add("Birth 1950", "birth", "1950", "child");
                await Add("Birth 1900", "death", null);
                await Add("Birth 1900", "birth", "1900", "child");
                await Add("Nothing else", "death", null);
                await Add("Death after", "death", "after 1980");
                await Add("Death after", "birth", "1950", "child");
                await Add("Burial only", "burial", "2010");
                await Add("Living", "birth", "1990", "child");
            },
            ct);

        async Task<AudienceRules> PublicRulesAsync()
        {
            await using AsyncServiceScope fresh = provider.CreateAsyncScope();
            return await fresh.ServiceProvider.GetRequiredService<ReadAudience>().ForAsync(Actor.Public, ct);
        }

        AudienceRules unset = await PublicRulesAsync();
        foreach ((string name, Guid id) in people)
        {
            Assert.Equal(name == "Living", unset.IsMasked(id));
        }

        InstanceSettings settings = services.GetRequiredService<InstanceSettings>();
        AccessSettings access = await settings.GetAsync<AccessSettings>(ct);
        access.RecentDeathYears = 25;
        await settings.SetAsync(editor, access, ct);

        AudienceRules rules = await PublicRulesAsync();
        string[] masked =
        [
            "Living", "Death 2010", "Two deaths", "Death between", "Burial 2015", "Birth 1950", "Nothing else", "Death after", "Burial only",
        ];
        foreach ((string name, Guid id) in people)
        {
            Assert.True(masked.Contains(name) == rules.IsMasked(id), name);
        }

        Assert.NotNull(rules.MaskedName(people["Death 2010"]));
        await using AsyncServiceScope editorScope = provider.CreateAsyncScope();
        AudienceRules editorRules = await editorScope.ServiceProvider.GetRequiredService<ReadAudience>().ForAsync(editor, ct);
        Assert.False(editorRules.Masks);
    }

    [Fact]
    public async Task Inferred_deaths_are_shown_in_full_only_with_the_setting_and_follow_each_write()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        TestClock clock = new() { UtcNow = new DateTimeOffset(2026, 12, 15, 0, 0, 0, TimeSpan.Zero) };
        await using ServiceProvider provider = TestServices.Build(database.ConnectionString, s => s.AddSingleton<TimeProvider>(clock));
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        IServiceProvider services = scope.ServiceProvider;
        Actor editor = await TestActors.CreateAsync(services, "infer-editor", ct);
        Guid mother = await TestTrees.AddPersonAsync(services, editor, "Mother Person", "female", ct);
        Guid child = await TestTrees.AddPersonAsync(services, editor, "Child Person", "male", ct);
        Guid undatedDeath = await TestTrees.AddPersonAsync(services, editor, "Undated Death", "male", ct);
        Guid nothing = await TestTrees.AddPersonAsync(services, editor, "Nothing Known", "male", ct);
        Guid birth = Guid.Empty;
        Guid relationship = Guid.Empty;
        await TestWrites.RunAsync(
            services,
            editor,
            async (writes, token) =>
            {
                async Task<Guid> Add(Guid person, string type, string? date, string role)
                {
                    Guid fact = await writes.CreateFactAsync(type, null, null, date, null, 0, null, token);
                    await writes.CreateFactParticipantAsync(fact, person, role, null, token);
                    return fact;
                }

                birth = await Add(child, "birth", "1925", "child");
                await Add(undatedDeath, "death", null, "subject");
                await Add(undatedDeath, "residence", "1890", "subject");
                relationship = await writes.CreateRelationshipAsync(mother, child, "birth", null, 0, null, token);
            },
            ct);

        async Task<Guid[]> MaskedAsync(bool infers, int? recentDeathYears = null)
        {
            await using AsyncServiceScope fresh = provider.CreateAsyncScope();
            InstanceSettings settings = fresh.ServiceProvider.GetRequiredService<InstanceSettings>();
            AccessSettings access = await settings.GetAsync<AccessSettings>(ct);
            access.InfersDeaths = infers;
            access.RecentDeathYears = recentDeathYears;
            await settings.SetAsync(editor, access, ct);
            ReadAudience audience = fresh.ServiceProvider.GetRequiredService<ReadAudience>();
            AudienceRules rules = await audience.ForAsync(Actor.Public, ct);
            Guid[] all = [mother, child, undatedDeath, nothing];
            return [.. all.Where(rules.IsMasked)];
        }

        async Task<LifeStatusView?> StatusAsync(Guid person)
        {
            await using AsyncServiceScope fresh = provider.CreateAsyncScope();
            return (await fresh.ServiceProvider.GetRequiredService<PersonService>().GetAsync(editor, person, ct))!.LifeStatus;
        }

        // Editors read the status either way.
        Assert.Equal([mother, child, nothing], await MaskedAsync(infers: false));
        Assert.Equal(new LifeStatusView("deceased", "child", 1925), await StatusAsync(mother));
        Assert.Equal([child, nothing], await MaskedAsync(infers: true));

        // An undated death counts as recent, unless the birth was long ago by what the setting lets count.
        Assert.Equal([mother, child, undatedDeath, nothing], await MaskedAsync(infers: false, recentDeathYears: 25));
        Assert.Equal([child, nothing], await MaskedAsync(infers: true, recentDeathYears: 25));

        await using (AsyncServiceScope fresh = provider.CreateAsyncScope())
        {
            ReadAudience audience = fresh.ServiceProvider.GetRequiredService<ReadAudience>();
            Assert.Equal(1, await audience.CountInferredDeathsAsync(new AccessSettings(), ct));
            Assert.Equal(2, await audience.CountInferredDeathsAsync(new AccessSettings { RecentDeathYears = 25, InfersDeaths = true }, ct));
        }

        // A later birth for the child, or a doubt about the relationship, reaches the mother with the write that makes it.
        await TestWrites.RunAsync(services, editor, (writes, token) => writes.UpdateFactAsync(birth, null, null, "1960", null, null, token), ct);
        Assert.Equal(new LifeStatusView("unknown", "no_dates", null), await StatusAsync(mother));
        Assert.Equal([mother, child, nothing], await MaskedAsync(infers: true));
        await TestWrites.RunAsync(services, editor, (writes, token) => writes.UpdateFactAsync(birth, null, null, "1925", null, null, token), ct);
        Assert.Equal([child, nothing], await MaskedAsync(infers: true));
        await services.GetRequiredService<RelationshipService>().DeleteAsync(editor, relationship, ct);
        Assert.Equal([mother, child, nothing], await MaskedAsync(infers: true));
    }
}
