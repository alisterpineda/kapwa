using Kapwa.Core;
using Kapwa.Core.Conclusions;
using Kapwa.Core.Model;
using Kapwa.Core.Reads;
using Kapwa.Core.Services;
using Kapwa.Core.Settings;

using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Kapwa.Tests;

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

        Guid ana = (await services.GetRequiredService<ConclusionService>().CreateAsync(
            editor,
            new NewConclusion("person", new NewPerson("Ana Reyes", "female", [new("given", "Ana"), new("paternal_surname", "Reyes")]), null, null),
            ct)).Id;
        Guid dead = await TestTrees.AddPersonAsync(services, editor, "Old Person", "male", ct);
        await TestWrites.RunAsync(
            services,
            editor,
            async (writes, token) =>
            {
                Guid fact = await writes.CreateFactAsync("death", null, "1990", null, 0, null, token);
                await writes.CreateFactParticipantAsync(fact, dead, "subject", null, token);
            },
            ct);

        ReadAudience audience = services.GetRequiredService<ReadAudience>();
        Actor visitor = Actor.Visitor;
        Actor viewer = new(Guid.NewGuid(), "viewer", "web") { Audience = Audience.Viewer };

        AudienceRules full = await audience.ForAsync(editor, ct);
        Assert.False(full.Masks);
        Assert.False(full.IsMasked(ana));

        // The defaults: viewers see everyone, visitors see living people masked as their surname with relationships.
        AudienceRules viewers = await audience.ForAsync(viewer, ct);
        Assert.False(viewers.Masks);
        Assert.False(viewers.IsMasked(ana));
        Assert.True(viewers.ShowsSourceFiles);

        AudienceRules visitors = await audience.ForAsync(visitor, ct);
        Assert.True(visitors.IsMasked(ana));
        Assert.False(visitors.IsMasked(dead));
        Assert.True(visitors.FactsProtected(ana));
        Assert.True(visitors.CitationsProtected(ana));
        Assert.False(visitors.Unlinked(ana));
        Assert.False(visitors.ShowsSourceFiles);
        Assert.Equal("Living Reyes", visitors.MaskedName(ana)!.Display);
        Assert.Equal("reyes", visitors.MaskedName(ana)!.SortKey);
        Assert.Null(visitors.MaskedName(dead));
        Assert.Same(visitors.Settings, (await audience.ForAsync(visitor, ct)).Settings);

        InstanceSettings settings = services.GetRequiredService<InstanceSettings>();
        AccessSettings access = await settings.GetAsync<AccessSettings>(ct);
        access.Visitors = new AudienceSettings { Level = AudienceSettings.Hidden };
        await settings.SetAsync(editor, access, ct);

        // A fresh scope reads the new settings; the first scope kept the rules it loaded.
        await using AsyncServiceScope next = provider.CreateAsyncScope();
        AudienceRules hidden = await next.ServiceProvider.GetRequiredService<ReadAudience>().ForAsync(visitor, ct);
        Assert.True(hidden.IsHidden(ana));
        Assert.True(hidden.Unlinked(ana));
        Assert.False(hidden.IsHidden(dead));
        Assert.Null(hidden.MaskedName(ana));
    }
}
