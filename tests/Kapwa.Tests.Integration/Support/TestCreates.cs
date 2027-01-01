using Kapwa.Core;
using Kapwa.Core.Reads;
using Kapwa.Core.Services;

using Microsoft.Extensions.DependencyInjection;

namespace Kapwa.Tests.Integration.Support;

// Creates a person, fact, relationship, possible match or place that cites no citation, through the services the REST API and MCP tools use.
public sealed class TestCreates(IServiceProvider services)
{
    public Task<CreatePersonResult> PersonAsync(Actor actor, NewPerson person, CancellationToken ct) =>
        services.GetRequiredService<PersonEditService>().CreateAsync(actor, person, ct);

    public Task<CreateFactResult> FactAsync(Actor actor, NewFact fact, CancellationToken ct) =>
        services.GetRequiredService<FactService>().CreateAsync(actor, fact, ct);

    public Task<CreateRelationshipResult> RelationshipAsync(Actor actor, NewRelationship relationship, CancellationToken ct) =>
        services.GetRequiredService<RelationshipService>().CreateAsync(actor, relationship, ct);

    // The ID of the possible match made.
    public async Task<Guid> PossibleMatchAsync(Actor actor, NewPossibleMatch match, CancellationToken ct) =>
        (await services.GetRequiredService<PossibleMatchService>().CreateAsync(actor, match, ct)).PossibleMatchId;

    public Task<CreatePlaceResult> PlaceAsync(Actor actor, NewPlace place, CancellationToken ct) =>
        services.GetRequiredService<PlaceService>().CreateAsync(actor, place, ct);
}
