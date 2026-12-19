using Kapwa.Core;
using Kapwa.Core.Reads;
using Kapwa.Core.Services;

using Microsoft.Extensions.DependencyInjection;

namespace Kapwa.Tests.Integration.Support;

// Creates a person, fact, relationship or place that cites no citation, through the services the REST API and MCP tools use.
public sealed class TestCreates(IServiceProvider services)
{
    public Task<CreatePersonResult> PersonAsync(Actor actor, NewPerson person, CancellationToken ct) =>
        services.GetRequiredService<PersonEditService>().CreateAsync(actor, person, ct);

    public Task<CreateFactResult> FactAsync(Actor actor, NewFact fact, CancellationToken ct) =>
        services.GetRequiredService<FactService>().CreateAsync(actor, fact, ct);

    public Task<CreateRelationshipResult> RelationshipAsync(Actor actor, NewRelationship relationship, CancellationToken ct) =>
        services.GetRequiredService<RelationshipService>().CreateAsync(actor, relationship, ct);

    public Task<CreatePlaceResult> PlaceAsync(Actor actor, NewPlace place, CancellationToken ct) =>
        services.GetRequiredService<PlaceService>().CreateAsync(actor, place, ct);
}
