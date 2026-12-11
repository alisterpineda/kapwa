using System.Security.Claims;

using Kapwa.Api.Auth;
using Kapwa.Core.Batches;
using Kapwa.Core.Conclusions;
using Kapwa.Core.Reads;
using Kapwa.Core.Services;

namespace Kapwa.Api.Rest;

public static class PersonEndpoints
{
    public static IEndpointRouteBuilder MapPersons(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/persons/{personId:guid}", GetAsync).RequireWebSession();
        app.MapGet("/api/persons/{personId:guid}/pedigree", GetPedigreeAsync).RequireWebSession();
        app.MapGet("/api/persons/{personId:guid}/descendants", GetDescendantsAsync).RequireWebSession();
        app.MapGet("/api/persons/{personId:guid}/images", GetImagesAsync).RequireWebSession();
        app.MapPost("/api/persons", CreateAsync).RequireWebWrite();
        app.MapPut("/api/persons/{personId:guid}", UpdateAsync).RequireWebWrite();
        app.MapPost("/api/persons/{personId:guid}/names", AddNameAsync).RequireWebWrite();
        app.MapPut("/api/person-names/{nameId:guid}", UpdateNameAsync).RequireWebWrite();
        app.MapDelete("/api/person-names/{nameId:guid}", DeleteNameAsync).RequireWebWrite();
        app.MapPut("/api/persons/{personId:guid}/name-order", OrderNamesAsync).RequireWebWrite();
        app.MapPut("/api/persons/{personId:guid}/fact-order", OrderFactsAsync).RequireWebWrite();
        app.MapPost("/api/persons/{personId:guid}/relatives", AddRelativeAsync).RequireWebWrite();
        app.MapPost("/api/persons/{personId:guid}/facts", AddFactAsync).RequireWebWrite();
        app.MapDelete("/api/persons/{personId:guid}", DeleteAsync).RequireWebWrite();
        return app;
    }

    private static Task<IResult> CreateAsync(ClaimsPrincipal user, ConclusionService conclusions, NewPerson person, CancellationToken ct) =>
        RestResults.WriteAsync(async () =>
        {
            CreateConclusionResult created = await conclusions.CreateAsync(
                ActorClaims.ToWebActor(user), new NewConclusion("person", Person: person), null, ct);
            return Results.Ok(new { id = created.Id });
        });

    public sealed record PersonDetails(string Sex, string LivingStatus, Guid? PortraitMediaId = null);

    public sealed record NameOrder(IReadOnlyList<Guid> NameIds);

    public sealed record FactOrder(IReadOnlyList<Guid> FactIds);

    private static Task<IResult> UpdateAsync(ClaimsPrincipal user, PersonEditService edits, Guid personId, PersonDetails details, CancellationToken ct) =>
        RestResults.WriteAsync(async () =>
        {
            await edits.UpdateAsync(ActorClaims.ToWebActor(user), personId, details.Sex, details.LivingStatus, details.PortraitMediaId, ct);
            return Results.NoContent();
        });

    private static Task<IResult> DeleteAsync(ClaimsPrincipal user, PersonEditService edits, Guid personId, CancellationToken ct) =>
        RestResults.WriteAsync(async () =>
        {
            await edits.DeleteAsync(ActorClaims.ToWebActor(user), personId, ct);
            return Results.NoContent();
        });

    private static Task<IResult> AddRelativeAsync(ClaimsPrincipal user, PersonEditService edits, Guid personId, NewRelative relative, CancellationToken ct) =>
        RestResults.WriteAsync(async () =>
        {
            AddedRelative added = await edits.AddRelativeAsync(ActorClaims.ToWebActor(user), personId, relative, ct);
            return Results.Ok(new { relationshipId = added.RelationshipId, factId = added.FactId, personId = added.PersonId });
        });

    private static Task<IResult> AddFactAsync(ClaimsPrincipal user, PersonEditService edits, Guid personId, NewPersonFact fact, CancellationToken ct) =>
        RestResults.WriteAsync(async () =>
        {
            AddedPersonFact added = await edits.AddFactAsync(ActorClaims.ToWebActor(user), personId, fact, ct);
            return Results.Ok(new { factId = added.FactId, citationLinkIds = added.CitationLinkIds });
        });

    private static Task<IResult> AddNameAsync(ClaimsPrincipal user, PersonEditService edits, Guid personId, NewPersonName name, CancellationToken ct) =>
        RestResults.WriteAsync(async () =>
            Results.Ok(new { id = await edits.AddNameAsync(ActorClaims.ToWebActor(user), personId, name, ct) }));

    private static Task<IResult> UpdateNameAsync(ClaimsPrincipal user, PersonEditService edits, Guid nameId, NewPersonName name, CancellationToken ct) =>
        RestResults.WriteAsync(async () =>
        {
            await edits.UpdateNameAsync(ActorClaims.ToWebActor(user), nameId, name, ct);
            return Results.NoContent();
        });

    private static Task<IResult> DeleteNameAsync(ClaimsPrincipal user, PersonEditService edits, Guid nameId, CancellationToken ct) =>
        RestResults.WriteAsync(async () =>
        {
            await edits.DeleteNameAsync(ActorClaims.ToWebActor(user), nameId, ct);
            return Results.NoContent();
        });

    private static Task<IResult> OrderNamesAsync(ClaimsPrincipal user, PersonEditService edits, Guid personId, NameOrder order, CancellationToken ct) =>
        RestResults.WriteAsync(async () =>
        {
            await edits.OrderNamesAsync(ActorClaims.ToWebActor(user), personId, order.NameIds, ct);
            return Results.NoContent();
        });

    private static Task<IResult> OrderFactsAsync(ClaimsPrincipal user, PersonEditService edits, Guid personId, FactOrder order, CancellationToken ct) =>
        RestResults.WriteAsync(async () =>
        {
            await edits.OrderFactsAsync(ActorClaims.ToWebActor(user), personId, order.FactIds, ct);
            return Results.NoContent();
        });

    private static async Task<IResult> GetAsync(ClaimsPrincipal user, PersonService persons, Guid personId, CancellationToken ct)
    {
        PersonView? view = await persons.GetAsync(ActorClaims.ToWebActor(user), personId, ct);
        return view is null ? RestResults.NotFound("person_not_found", "No such person.") : Results.Ok(view);
    }

    // The images on citations naming the person, from which their photo is chosen.
    private static async Task<IResult> GetImagesAsync(ClaimsPrincipal user, PersonService persons, Guid personId, CancellationToken ct)
    {
        IReadOnlyList<MediaView>? images = await persons.ImagesAsync(ActorClaims.ToWebActor(user), personId, ct);
        return images is null ? RestResults.NotFound("person_not_found", "No such person.") : Results.Ok(images);
    }

    // The person's ancestors, the person counting as the first of the generations; 400 when generations is out of range.
    private static async Task<IResult> GetPedigreeAsync(ClaimsPrincipal user, PedigreeService pedigrees, Guid personId, int? generations, CancellationToken ct)
    {
        try
        {
            PedigreeView? view = await pedigrees.GetAsync(ActorClaims.ToWebActor(user), personId, generations ?? PedigreeService.DefaultGenerations, ct);
            return view is null ? RestResults.NotFound("person_not_found", "No such person.") : Results.Ok(view);
        }
        catch (BatchRejectedException rejected)
        {
            return RestResults.Rejected(rejected);
        }
    }

    // The person's descendants, generations down; 400 when generations is out of range.
    private static async Task<IResult> GetDescendantsAsync(ClaimsPrincipal user, DescendantsService descendants, Guid personId, int? generations, CancellationToken ct)
    {
        try
        {
            DescendantsView? view = await descendants.GetAsync(ActorClaims.ToWebActor(user), personId, generations ?? DescendantsService.DefaultGenerations, ct);
            return view is null ? RestResults.NotFound("person_not_found", "No such person.") : Results.Ok(view);
        }
        catch (BatchRejectedException rejected)
        {
            return RestResults.Rejected(rejected);
        }
    }
}