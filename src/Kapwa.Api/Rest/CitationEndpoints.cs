using System.Security.Claims;

using Kapwa.Api.Auth;
using Kapwa.Core.Evidence;
using Kapwa.Core.Links;
using Kapwa.Core.Reads;
using Kapwa.Core.Services;
using Kapwa.Core.Writes;

namespace Kapwa.Api.Rest;

public static class CitationEndpoints
{
    public static IEndpointRouteBuilder MapCitations(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/citations/{citationId:guid}", GetAsync).RequireTreeRead();
        app.MapPost("/api/citations", CreateAsync).RequireTreeWrite();
        app.MapPut("/api/citations/{citationId:guid}", UpdateAsync).RequireTreeWrite();
        app.MapDelete("/api/citations/{citationId:guid}", DeleteAsync).RequireTreeWrite();
        app.MapGet("/api/sources/{sourceId:guid}", GetSourceAsync).RequireTreeRead();
        app.MapPost("/api/sources", CreateSourceAsync).RequireTreeWrite();
        app.MapPut("/api/sources/{sourceId:guid}", UpdateSourceAsync).RequireTreeWrite();
        app.MapDelete("/api/sources/{sourceId:guid}", DeleteSourceAsync).RequireTreeWrite();
        app.MapPost("/api/sources/{sourceId:guid}/holdings", AddHoldingAsync).RequireTreeWrite();
        app.MapPut("/api/holdings/{holdingId:guid}", UpdateHoldingAsync).RequireTreeWrite();
        app.MapDelete("/api/holdings/{holdingId:guid}", RemoveHoldingAsync).RequireTreeWrite();
        app.MapPost("/api/citations/{citationId:guid}/names", AddNameAsync).RequireTreeWrite();
        app.MapPost("/api/citations/{citationId:guid}/facts", AddFactAsync).RequireTreeWrite();
        app.MapPost("/api/citations/{citationId:guid}/relationships", AddRelationshipAsync).RequireTreeWrite();
        app.MapPut("/api/citation-names/{citationNameId:guid}", UpdateNameAsync).RequireTreeWrite();
        app.MapDelete("/api/citation-names/{citationNameId:guid}", DeleteNameAsync).RequireTreeWrite();
        app.MapPut("/api/citation-names/{citationNameId:guid}/person", LinkNameAsync).RequireTreeWrite();
        app.MapDelete("/api/citation-names/{citationNameId:guid}/person", UnlinkNameAsync).RequireTreeWrite();
        app.MapDelete("/api/citation-links/{linkId:guid}", DeleteCitationLinkAsync).RequireTreeWrite();
        return app;
    }

    // A new citation name, with the person it stands for when the body gives one.
    public sealed record NewName(string NameAsWritten, string? Notes = null, Guid? PersonId = null, NewPerson? Person = null, string? Role = null)
        : PersonChoice(PersonId, Person);

    public sealed record NameDetails(string NameAsWritten, string? Notes = null, string? Role = null);

    private static async Task<IResult> GetAsync(ClaimsPrincipal user, CitationService citations, Guid citationId, CancellationToken ct)
    {
        CitationView? view = await citations.GetAsync(ActorClaims.ToReadActor(user), citationId, ct);
        return view is null ? RestResults.NotFound("citation_not_found", "No such citation.") : Results.Ok(view);
    }

    private static async Task<IResult> GetSourceAsync(ClaimsPrincipal user, BrowseService browse, Guid sourceId, CancellationToken ct)
    {
        SourcePageView? view = await browse.SourceAsync(ActorClaims.ToReadActor(user), sourceId, ct);
        return view is null ? RestResults.NotFound("source_not_found", "No such source.") : Results.Ok(view);
    }

    private static async Task<IResult> CreateAsync(ClaimsPrincipal user, CitationSaveService citations, CitationSave save, CancellationToken ct)
    {
        return Results.Ok(await citations.CreateAsync(ActorClaims.ToWebActor(user), save, ct));
    }

    private static async Task<IResult> UpdateAsync(ClaimsPrincipal user, CitationSaveService citations, Guid citationId, CitationSave save, CancellationToken ct)
    {
        await citations.UpdateAsync(ActorClaims.ToWebActor(user), citationId, save, ct);
        return Results.NoContent();
    }

    private static async Task<IResult> DeleteAsync(ClaimsPrincipal user, CitationSaveService citations, Guid citationId, string? factsAndRelationships, CancellationToken ct)
    {
        if (factsAndRelationships is not (null or "keep" or "remove"))
        {
            throw new WriteRejectedException("invalid_value", "factsAndRelationships is keep or remove.");
        }

        await citations.DeleteAsync(ActorClaims.ToWebActor(user), citationId, factsAndRelationships == "remove", ct);
        return Results.NoContent();
    }

    private static async Task<IResult> CreateSourceAsync(ClaimsPrincipal user, SourceService sources, NewSource source, CancellationToken ct)
    {
        return Results.Ok(new { id = await sources.CreateAsync(ActorClaims.ToWebActor(user), source, ct) });
    }

    private static async Task<IResult> UpdateSourceAsync(ClaimsPrincipal user, SourceService sources, Guid sourceId, NewSource source, CancellationToken ct)
    {
        await sources.UpdateAsync(ActorClaims.ToWebActor(user), sourceId, source, ct);
        return Results.NoContent();
    }

    private static async Task<IResult> DeleteSourceAsync(ClaimsPrincipal user, SourceService sources, Guid sourceId, CancellationToken ct)
    {
        await sources.DeleteAsync(ActorClaims.ToWebActor(user), sourceId, ct);
        return Results.NoContent();
    }

    private static async Task<IResult> AddHoldingAsync(ClaimsPrincipal user, SourceService sources, Guid sourceId, NewHolding holding, CancellationToken ct)
    {
        return Results.Ok(new { id = await sources.AddHoldingAsync(ActorClaims.ToWebActor(user), sourceId, holding, ct) });
    }

    private static async Task<IResult> UpdateHoldingAsync(ClaimsPrincipal user, SourceService sources, Guid holdingId, HoldingDetails holding, CancellationToken ct)
    {
        await sources.UpdateHoldingAsync(ActorClaims.ToWebActor(user), holdingId, holding, ct);
        return Results.NoContent();
    }

    private static async Task<IResult> RemoveHoldingAsync(ClaimsPrincipal user, SourceService sources, Guid holdingId, CancellationToken ct)
    {
        await sources.RemoveHoldingAsync(ActorClaims.ToWebActor(user), holdingId, ct);
        return Results.NoContent();
    }

    private static async Task<IResult> AddNameAsync(ClaimsPrincipal user, CitationEditService edits, Guid citationId, NewName name, CancellationToken ct)
    {
        PersonChoice? person = name.PersonId is null && name.Person is null ? null : name;
        AddedCitationName added = await edits.AddNameAsync(ActorClaims.ToWebActor(user), citationId, name.NameAsWritten, name.Notes, name.Role, person, ct);
        return Results.Ok(new { id = added.Id, personId = added.PersonId });
    }

    private static async Task<IResult> AddFactAsync(ClaimsPrincipal user, CitationEditService edits, Guid citationId, NewCitedFact fact, CancellationToken ct)
    {
        AddedCitationLink added = await edits.AddFactAsync(ActorClaims.ToWebActor(user), citationId, fact, ct);
        return Results.Ok(new { factId = added.TargetId, citationLinkId = added.CitationLinkId, created = added.Created });
    }

    private static async Task<IResult> AddRelationshipAsync(ClaimsPrincipal user, CitationEditService edits, Guid citationId, NewCitedRelationship relationship, CancellationToken ct)
    {
        AddedCitationLink added = await edits.AddRelationshipAsync(ActorClaims.ToWebActor(user), citationId, relationship, ct);
        return Results.Ok(new { relationshipId = added.TargetId, citationLinkId = added.CitationLinkId, created = added.Created });
    }

    private static async Task<IResult> DeleteCitationLinkAsync(ClaimsPrincipal user, CitationEditService edits, Guid linkId, CancellationToken ct)
    {
        await edits.DeleteCitationLinkAsync(ActorClaims.ToWebActor(user), linkId, ct);
        return Results.NoContent();
    }

    private static async Task<IResult> UpdateNameAsync(ClaimsPrincipal user, CitationEditService edits, Guid citationNameId, NameDetails name, CancellationToken ct)
    {
        await edits.UpdateNameAsync(ActorClaims.ToWebActor(user), citationNameId, name.NameAsWritten, name.Notes, name.Role, ct);
        return Results.NoContent();
    }

    private static async Task<IResult> DeleteNameAsync(ClaimsPrincipal user, CitationEditService edits, Guid citationNameId, CancellationToken ct)
    {
        await edits.DeleteNameAsync(ActorClaims.ToWebActor(user), citationNameId, ct);
        return Results.NoContent();
    }

    private static async Task<IResult> LinkNameAsync(ClaimsPrincipal user, CitationEditService edits, Guid citationNameId, PersonChoice person, CancellationToken ct)
    {
        Guid personId = await edits.LinkNameAsync(ActorClaims.ToWebActor(user), citationNameId, person, ct);
        return Results.Ok(new { personId });
    }

    private static async Task<IResult> UnlinkNameAsync(ClaimsPrincipal user, CitationEditService edits, Guid citationNameId, CancellationToken ct)
    {
        await edits.UnlinkNameAsync(ActorClaims.ToWebActor(user), citationNameId, ct);
        return Results.NoContent();
    }
}