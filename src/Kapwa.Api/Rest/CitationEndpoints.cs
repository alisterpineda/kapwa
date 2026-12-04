using System.Security.Claims;

using Kapwa.Api.Auth;
using Kapwa.Core.Conclusions;
using Kapwa.Core.Evidence;
using Kapwa.Core.Links;
using Kapwa.Core.Reads;
using Kapwa.Core.Services;

namespace Kapwa.Api.Rest;

public static class CitationEndpoints
{
    public static IEndpointRouteBuilder MapCitations(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/citations/{citationId:guid}", GetAsync).RequireWebSession();
        app.MapPost("/api/citations", CreateAsync).RequireWebWrite();
        app.MapPut("/api/citations/{citationId:guid}", UpdateAsync).RequireWebWrite();
        app.MapGet("/api/sources/{sourceId:guid}", GetSourceAsync).RequireWebSession();
        app.MapPut("/api/sources/{sourceId:guid}", UpdateSourceAsync).RequireWebWrite();
        app.MapPost("/api/citations/{citationId:guid}/names", AddNameAsync).RequireWebWrite();
        app.MapPost("/api/citations/{citationId:guid}/facts", AddFactAsync).RequireWebWrite();
        app.MapPost("/api/citations/{citationId:guid}/relationships", AddRelationshipAsync).RequireWebWrite();
        app.MapPut("/api/citation-names/{citationNameId:guid}", UpdateNameAsync).RequireWebWrite();
        app.MapDelete("/api/citation-names/{citationNameId:guid}", DeleteNameAsync).RequireWebWrite();
        app.MapPut("/api/citation-names/{citationNameId:guid}/person", LinkNameAsync).RequireWebWrite();
        app.MapDelete("/api/citation-names/{citationNameId:guid}/person", UnlinkNameAsync).RequireWebWrite();
        return app;
    }

    // A new entry name, with the person it stands for when the body gives one.
    public sealed record NewName(string NameAsWritten, string? Description = null, Guid? PersonId = null, NewPerson? Person = null)
        : PersonChoice(PersonId, Person);

    public sealed record NameDetails(string NameAsWritten, string? Description = null);

    public sealed record SourceDetails(string Title, string? Notes);

    private static async Task<IResult> GetAsync(ClaimsPrincipal user, CitationService citations, Guid citationId, CancellationToken ct)
    {
        CitationView? view = await citations.GetAsync(ActorClaims.ToWebActor(user), citationId, ct);
        return view is null ? RestResults.NotFound("citation_not_found", "No such citation.") : Results.Ok(view);
    }

    private static async Task<IResult> GetSourceAsync(ClaimsPrincipal user, BrowseService browse, Guid sourceId, CancellationToken ct)
    {
        SourcePageView? view = await browse.SourceAsync(ActorClaims.ToWebActor(user), sourceId, ct);
        return view is null ? RestResults.NotFound("source_not_found", "No such source.") : Results.Ok(view);
    }

    private static Task<IResult> CreateAsync(ClaimsPrincipal user, EntryEditService edits, NewHandCitation entry, CancellationToken ct) =>
        RestResults.WriteAsync(async () =>
        {
            CreatedCitation created = await edits.CreateCitationAsync(ActorClaims.ToWebActor(user), entry, ct);
            return Results.Ok(new { id = created.Id, sourceId = created.SourceId });
        });

    private static Task<IResult> UpdateAsync(ClaimsPrincipal user, EntryEditService edits, Guid citationId, NewCitation citation, CancellationToken ct) =>
        RestResults.WriteAsync(async () =>
        {
            await edits.UpdateCitationAsync(ActorClaims.ToWebActor(user), citationId, citation, ct);
            return Results.NoContent();
        });

    private static Task<IResult> UpdateSourceAsync(ClaimsPrincipal user, EntryEditService edits, Guid sourceId, SourceDetails details, CancellationToken ct) =>
        RestResults.WriteAsync(async () =>
        {
            await edits.UpdateSourceAsync(ActorClaims.ToWebActor(user), sourceId, details.Title, details.Notes, ct);
            return Results.NoContent();
        });

    private static Task<IResult> AddNameAsync(ClaimsPrincipal user, EntryEditService edits, Guid citationId, NewName name, CancellationToken ct) =>
        RestResults.WriteAsync(async () =>
        {
            PersonChoice? person = name.PersonId is null && name.Person is null ? null : name;
            AddedCitationName added = await edits.AddNameAsync(ActorClaims.ToWebActor(user), citationId, name.NameAsWritten, name.Description, person, ct);
            return Results.Ok(new { id = added.Id, personId = added.PersonId });
        });

    private static Task<IResult> AddFactAsync(ClaimsPrincipal user, EntryEditService edits, Guid citationId, NewCitedFact fact, CancellationToken ct) =>
        RestResults.WriteAsync(async () =>
        {
            AddedCitedConclusion added = await edits.AddFactAsync(ActorClaims.ToWebActor(user), citationId, fact, ct);
            return Results.Ok(new { factId = added.TargetId, citationLinkId = added.CitationLinkId, created = added.Created });
        });

    private static Task<IResult> AddRelationshipAsync(ClaimsPrincipal user, EntryEditService edits, Guid citationId, NewCitedRelationship relationship, CancellationToken ct) =>
        RestResults.WriteAsync(async () =>
        {
            AddedCitedConclusion added = await edits.AddRelationshipAsync(ActorClaims.ToWebActor(user), citationId, relationship, ct);
            return Results.Ok(new { relationshipId = added.TargetId, citationLinkId = added.CitationLinkId, created = added.Created });
        });

    private static Task<IResult> UpdateNameAsync(ClaimsPrincipal user, EntryEditService edits, Guid citationNameId, NameDetails name, CancellationToken ct) =>
        RestResults.WriteAsync(async () =>
        {
            await edits.UpdateNameAsync(ActorClaims.ToWebActor(user), citationNameId, name.NameAsWritten, name.Description, ct);
            return Results.NoContent();
        });

    private static Task<IResult> DeleteNameAsync(ClaimsPrincipal user, EntryEditService edits, Guid citationNameId, CancellationToken ct) =>
        RestResults.WriteAsync(async () =>
        {
            await edits.DeleteNameAsync(ActorClaims.ToWebActor(user), citationNameId, ct);
            return Results.NoContent();
        });

    private static Task<IResult> LinkNameAsync(ClaimsPrincipal user, EntryEditService edits, Guid citationNameId, PersonChoice person, CancellationToken ct) =>
        RestResults.WriteAsync(async () =>
        {
            Guid personId = await edits.LinkNameAsync(ActorClaims.ToWebActor(user), citationNameId, person, ct);
            return Results.Ok(new { personId });
        });

    private static Task<IResult> UnlinkNameAsync(ClaimsPrincipal user, EntryEditService edits, Guid citationNameId, CancellationToken ct) =>
        RestResults.WriteAsync(async () =>
        {
            await edits.UnlinkNameAsync(ActorClaims.ToWebActor(user), citationNameId, ct);
            return Results.NoContent();
        });
}
