using System.Security.Claims;

using Kapwa.Api.Auth;
using Kapwa.Core.ExternalIds;
using Kapwa.Core.Media;
using Kapwa.Core.Reads;
using Kapwa.Core.Services;
using Kapwa.Core.Writes;

using Microsoft.AspNetCore.Mvc;

namespace Kapwa.Api.Rest;

public static class PersonEndpoints
{
    // The photo form: an original, the framed photo and room for the form's fields and boundaries.
    private const long PhotoFormBytes = MediaLimits.PhotoOriginalBytes + MediaLimits.PersonPhotoBytes + 8_388_608;

    public static IEndpointRouteBuilder MapPersons(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/persons/{personId:guid}", GetAsync).RequireTreeRead();
        app.MapGet("/api/persons/{personId:guid}/pedigree", GetPedigreeAsync).RequireTreeRead();
        app.MapGet("/api/persons/{personId:guid}/descendants", GetDescendantsAsync).RequireTreeRead();
        app.MapGet("/api/persons/{personId:guid}/tree-siblings", GetTreeSiblingsAsync).RequireTreeRead();
        app.MapGet("/api/persons/{personId:guid}/map", GetMapAsync).RequireTreeRead();
        app.MapGet("/api/persons/{personId:guid}/kinship", GetKinshipAsync).RequireTreeRead();
        app.MapGet("/api/persons/{personId:guid}/merge-preview", GetMergePreviewAsync).RequireTreeWriterRead();
        app.MapPost("/api/persons/{personId:guid}/merge", MergeAsync).RequireTreeWrite();
        app.MapPost("/api/persons", CreateAsync).RequireTreeWrite();
        app.MapPut("/api/persons/{personId:guid}", UpdateAsync).RequireTreeWrite();
        app.MapPost("/api/persons/{personId:guid}/names", AddNameAsync).RequireTreeWrite();
        app.MapPut("/api/person-names/{nameId:guid}", UpdateNameAsync).RequireTreeWrite();
        app.MapDelete("/api/person-names/{nameId:guid}", DeleteNameAsync).RequireTreeWrite();
        app.MapPut("/api/persons/{personId:guid}/name-order", OrderNamesAsync).RequireTreeWrite();
        app.MapPost("/api/persons/{personId:guid}/external-ids", AddExternalIdAsync).RequireTreeWrite();
        app.MapPut("/api/external-ids/{externalIdId:guid}", UpdateExternalIdAsync).RequireTreeWrite();
        app.MapDelete("/api/external-ids/{externalIdId:guid}", DeleteExternalIdAsync).RequireTreeWrite();
        app.MapPut("/api/persons/{personId:guid}/fact-order", OrderFactsAsync).RequireTreeWrite();
        app.MapPost("/api/persons/{personId:guid}/relatives", AddRelativeAsync).RequireTreeWrite();
        app.MapPost("/api/persons/{personId:guid}/facts", AddFactAsync).RequireTreeWrite();
        app.MapDelete("/api/persons/{personId:guid}", DeleteAsync).RequireTreeWrite();
        app.MapPost("/api/persons/{personId:guid}/photo", SavePhotoAsync)
            .RequireTreeWrite()
            .WithMetadata(new RequestSizeLimitAttribute(PhotoFormBytes));
        app.MapDelete("/api/persons/{personId:guid}/photo", ClearPhotoAsync).RequireTreeWrite();
        app.MapGet("/api/persons/{personId:guid}/photo/{key}", GetPhotoAsync).RequireTreeRead();
        app.MapGet("/api/persons/{personId:guid}/photo-choices", GetPhotoChoicesAsync).RequireTreeWriterRead();
        return app;
    }

    // What merging the person into the one named by into would do.
    private static async Task<IResult> GetMergePreviewAsync(ClaimsPrincipal user, PersonMergeService merges, Guid personId, Guid into, CancellationToken ct) =>
        Results.Ok(await merges.PreviewAsync(ActorClaims.ToReadActor(user), personId, into, ct));

    private static async Task<IResult> MergeAsync(ClaimsPrincipal user, PersonMergeService merges, Guid personId, PersonMerge merge, CancellationToken ct)
    {
        await merges.MergeAsync(ActorClaims.ToWebActor(user), personId, merge, ct);
        return Results.NoContent();
    }

    private static async Task<IResult> CreateAsync(ClaimsPrincipal user, PersonEditService people, NewPerson person, CancellationToken ct)
    {
        CreatePersonResult created = await people.CreateAsync(ActorClaims.ToWebActor(user), person, ct);
        return Results.Ok(new { id = created.PersonId });
    }

    public sealed record PersonDetails(string Sex, string? Notes = null);

    public sealed record NameOrder(IReadOnlyList<Guid> NameIds);

    public sealed record FactOrder(IReadOnlyList<Guid> FactIds);

    private static async Task<IResult> UpdateAsync(ClaimsPrincipal user, PersonEditService edits, Guid personId, PersonDetails details, CancellationToken ct)
    {
        await edits.UpdateAsync(ActorClaims.ToWebActor(user), personId, details.Sex, details.Notes, ct);
        return Results.NoContent();
    }

    private static async Task<IResult> DeleteAsync(ClaimsPrincipal user, PersonEditService edits, Guid personId, CancellationToken ct)
    {
        await edits.DeleteAsync(ActorClaims.ToWebActor(user), personId, ct);
        return Results.NoContent();
    }

    private static async Task<IResult> AddRelativeAsync(ClaimsPrincipal user, PersonEditService edits, Guid personId, NewRelative relative, CancellationToken ct)
    {
        AddedRelative added = await edits.AddRelativeAsync(ActorClaims.ToWebActor(user), personId, relative, ct);
        return Results.Ok(new { relationshipId = added.RelationshipId, factId = added.FactId, personId = added.PersonId });
    }

    private static async Task<IResult> AddFactAsync(ClaimsPrincipal user, PersonEditService edits, Guid personId, NewPersonFact fact, CancellationToken ct)
    {
        AddedPersonFact added = await edits.AddFactAsync(ActorClaims.ToWebActor(user), personId, fact, ct);
        return Results.Ok(new { factId = added.FactId, citationLinkIds = added.CitationLinkIds });
    }

    private static async Task<IResult> AddNameAsync(ClaimsPrincipal user, PersonEditService edits, Guid personId, NewPersonName name, CancellationToken ct)
    {
        return Results.Ok(new { id = await edits.AddNameAsync(ActorClaims.ToWebActor(user), personId, name, ct) });
    }

    private static async Task<IResult> UpdateNameAsync(ClaimsPrincipal user, PersonEditService edits, Guid nameId, NewPersonName name, CancellationToken ct)
    {
        await edits.UpdateNameAsync(ActorClaims.ToWebActor(user), nameId, name, ct);
        return Results.NoContent();
    }

    private static async Task<IResult> DeleteNameAsync(ClaimsPrincipal user, PersonEditService edits, Guid nameId, CancellationToken ct)
    {
        await edits.DeleteNameAsync(ActorClaims.ToWebActor(user), nameId, ct);
        return Results.NoContent();
    }

    private static async Task<IResult> AddExternalIdAsync(ClaimsPrincipal user, PersonEditService edits, Guid personId, NewExternalId externalId, CancellationToken ct)
    {
        CreateExternalIdResult created = await edits.AddExternalIdAsync(ActorClaims.ToWebActor(user), personId, externalId, ct);
        return Results.Ok(new { id = created.ExternalIdId });
    }

    private static async Task<IResult> UpdateExternalIdAsync(ClaimsPrincipal user, PersonEditService edits, Guid externalIdId, NewExternalId externalId, CancellationToken ct)
    {
        await edits.UpdateExternalIdAsync(ActorClaims.ToWebActor(user), externalIdId, externalId, ct);
        return Results.NoContent();
    }

    private static async Task<IResult> DeleteExternalIdAsync(ClaimsPrincipal user, PersonEditService edits, Guid externalIdId, CancellationToken ct)
    {
        await edits.DeleteExternalIdAsync(ActorClaims.ToWebActor(user), externalIdId, ct);
        return Results.NoContent();
    }

    private static async Task<IResult> OrderNamesAsync(ClaimsPrincipal user, PersonEditService edits, Guid personId, NameOrder order, CancellationToken ct)
    {
        await edits.OrderNamesAsync(ActorClaims.ToWebActor(user), personId, order.NameIds, ct);
        return Results.NoContent();
    }

    private static async Task<IResult> OrderFactsAsync(ClaimsPrincipal user, PersonEditService edits, Guid personId, FactOrder order, CancellationToken ct)
    {
        await edits.OrderFactsAsync(ActorClaims.ToWebActor(user), personId, order.FactIds, ct);
        return Results.NoContent();
    }

    // The photo arrives as a multipart form: the framed JPEG as the file photo, one thing it was taken from and the frame as fractions.
    private static async Task<IResult> SavePhotoAsync(ClaimsPrincipal user, HttpRequest request, PersonPhotoService photos, Guid personId, CancellationToken ct)
    {
        if (!request.HasFormContentType)
        {
            throw new WriteRejectedException("invalid_value", "The photo must be sent as a multipart form.");
        }

        IFormCollection form = await request.ReadFormAsync(ct);
        IFormFile file = form.Files.GetFile("photo") ?? throw new WriteRejectedException("invalid_media", "The form has no photo file.");

        // One byte past the cap is enough to show the photo is too large.
        byte[] photo = new byte[Math.Min(file.Length, MediaLimits.PersonPhotoBytes + 1)];
        await using (Stream content = file.OpenReadStream())
        {
            await content.ReadExactlyAsync(photo, ct);
        }

        IFormFile? original = form.Files.GetFile("original");
        await using Stream? originalContent = original?.OpenReadStream();
        PhotoUpload upload = new(
            photo,
            FormGuid(form, "fromMediaId"),
            FormGuid(form, "fromCitationImageId"),
            originalContent,
            original?.FileName,
            FormGuid(form, "sourceId"),
            form["sourceTitle"].ToString(),
            FormFraction(form, "frameLeft"),
            FormFraction(form, "frameTop"),
            FormFraction(form, "frameWidth"),
            FormFraction(form, "frameHeight"));
        PhotoSaved? saved = await photos.SaveAsync(ActorClaims.ToWebActor(user), personId, upload, ct);
        return saved is null ? RestResults.NotFound("person_not_found", "No such person.") : Results.Ok(new { key = saved.Key, sourceId = saved.SourceId });
    }

    // The person's current photo, named by its key so an old key reads as gone; read through the projection like the person.
    private static async Task<IResult> GetPhotoAsync(
        ClaimsPrincipal user, HttpResponse response, PersonService persons, IMediaStorage storage, Guid personId, string key, CancellationToken ct)
    {
        PersonView? view = await persons.GetAsync(ActorClaims.ToReadActor(user), personId, ct);
        if (view is null)
        {
            return RestResults.NotFound("person_not_found", "No such person.");
        }

        if (view.Photo is not { } photo || photo.Key != key)
        {
            return RestResults.NotFound("media_not_found", "The person has no photo with that key.");
        }

        Stream content = storage.OpenRead(photo.Key) ?? throw new WriteRejectedException("media_missing", "The file for this photo is no longer stored.");
        return MediaEndpoints.InlineImage(response, content, "image/jpeg");
    }

    // The files and citation images a photo can be taken from; q searches names, original file names and source titles, sha256 finds one set of bytes.
    private static async Task<IResult> GetPhotoChoicesAsync(
        ClaimsPrincipal user, PersonPhotoService photos, Guid personId, string? q, string? sha256, int? limit, CancellationToken ct)
    {
        PhotoChoicesResult? result = await photos.ChoicesAsync(ActorClaims.ToReadActor(user), personId, q, sha256, limit, ct);
        return result is null ? RestResults.NotFound("person_not_found", "No such person.") : Results.Ok(result);
    }

    private static async Task<IResult> ClearPhotoAsync(ClaimsPrincipal user, PersonPhotoService photos, Guid personId, CancellationToken ct) =>
        await photos.ClearAsync(ActorClaims.ToWebActor(user), personId, ct) ? Results.NoContent() : RestResults.NotFound("person_not_found", "No such person.");

    private static Guid? FormGuid(IFormCollection form, string name)
    {
        string? text = form[name].ToString();
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        return Guid.TryParse(text, out Guid id) ? id : throw new WriteRejectedException("invalid_value", $"{name} must be an ID.");
    }

    private static double FormFraction(IFormCollection form, string name) =>
        double.TryParse(form[name].ToString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double value)
            ? value
            : throw new WriteRejectedException("invalid_value", $"{name} must be a number.");

    private static async Task<IResult> GetAsync(ClaimsPrincipal user, HttpRequest request, PersonService persons, Guid personId, CancellationToken ct)
    {
        PersonView? view = await persons.GetAsync(ActorClaims.ToReadActor(user), personId, ct);
        return view is null ? await MergedOrNotFoundAsync(persons, request, personId, "", ct) : Results.Ok(view);
    }

    // The person's ancestors, the person counting as the first of the generations; 400 when generations is out of range.
    private static async Task<IResult> GetPedigreeAsync(
        ClaimsPrincipal user, HttpRequest request, PersonService persons, PedigreeService pedigrees, Guid personId, int? generations, CancellationToken ct)
    {
        PedigreeView? view = await pedigrees.GetAsync(ActorClaims.ToReadActor(user), personId, generations ?? PedigreeService.DefaultGenerations, ct);
        return view is null ? await MergedOrNotFoundAsync(persons, request, personId, "/pedigree", ct) : Results.Ok(view);
    }

    // The person's descendants, generations down; 400 when generations is out of range.
    private static async Task<IResult> GetDescendantsAsync(
        ClaimsPrincipal user, HttpRequest request, PersonService persons, DescendantsService descendants, Guid personId, int? generations, CancellationToken ct)
    {
        DescendantsView? view = await descendants.GetAsync(ActorClaims.ToReadActor(user), personId, generations ?? DescendantsService.DefaultGenerations, ct);
        return view is null ? await MergedOrNotFoundAsync(persons, request, personId, "/descendants", ct) : Results.Ok(view);
    }

    // The person with their siblings in the tree: the other people the tree draws the same parents for.
    private static async Task<IResult> GetTreeSiblingsAsync(
        ClaimsPrincipal user, HttpRequest request, PersonService persons, SiblingsService siblings, Guid personId, CancellationToken ct)
    {
        TreeSiblingsView? view = await siblings.GetAsync(ActorClaims.ToReadActor(user), personId, ct);
        return view is null ? await MergedOrNotFoundAsync(persons, request, personId, "/tree-siblings", ct) : Results.Ok(view);
    }

    // The places of the person's facts, as a map draws them.
    private static async Task<IResult> GetMapAsync(
        ClaimsPrincipal user, HttpRequest request, PersonService persons, PersonMapService maps, Guid personId, CancellationToken ct)
    {
        PersonMapResult? map = await maps.GetAsync(ActorClaims.ToReadActor(user), personId, ct);
        return map is null ? await MergedOrNotFoundAsync(persons, request, personId, "/map", ct) : Results.Ok(map);
    }

    // How the person named by to is related to the person; a merged person's ID answers for the person kept.
    private static async Task<IResult> GetKinshipAsync(ClaimsPrincipal user, KinshipService kinships, Guid personId, Guid to, CancellationToken ct)
    {
        KinshipView? view = await kinships.GetAsync(ActorClaims.ToReadActor(user), personId, to, ct);
        return view is null ? RestResults.NotFound("person_not_found", "No such person.") : Results.Ok(view);
    }

    // The answer of a read that found nobody: a merged person's ID leads to the same read of the person kept.
    private static async Task<IResult> MergedOrNotFoundAsync(PersonService persons, HttpRequest request, Guid personId, string read, CancellationToken ct) =>
        // Not permanent: a merge may be reverted.
        await persons.MergedIntoAsync(personId, ct) is { } keptId
            ? Results.Redirect($"/api/persons/{keptId}{read}{request.QueryString}")
            : RestResults.NotFound("person_not_found", "No such person.");
}
