using System.Security.Claims;

using Kapwa.Api.Auth;
using Kapwa.Core.ExternalIds;
using Kapwa.Core.Reads;
using Kapwa.Core.Services;

namespace Kapwa.Api.Rest;

public static class SearchEndpoints
{
    private const int DefaultLimit = 20;

    public static IEndpointRouteBuilder MapSearch(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/search", SearchAsync).RequireTreeRead();
        app.MapGet("/api/search/all", SearchAllAsync).RequireTreeRead();
        app.MapGet("/api/citations", CitationsAsync).RequireTreeRead();
        app.MapGet("/api/citations/list", ListCitationsAsync).RequireTreeRead();
        app.MapGet("/api/citations/list/sources", ListCitationSourcesAsync).RequireTreeRead();
        app.MapGet("/api/citations/list/repositories", ListCitationRepositoriesAsync).RequireTreeRead();
        app.MapGet("/api/persons", RecentPersonsAsync).RequireTreeRead();
        app.MapGet("/api/persons/list", ListPersonsAsync).RequireTreeRead();
        app.MapGet("/api/persons/list/surnames", ListSurnamesAsync).RequireTreeRead();
        app.MapGet("/api/places/list", ListPlacesAsync).RequireTreeRead();
        app.MapGet("/api/places/list/parents", ListPlaceParentsAsync).RequireTreeRead();
        app.MapGet("/api/sources/list", ListSourcesAsync).RequireTreeRead();
        app.MapGet("/api/sources/list/repositories", ListSourceRepositoriesAsync).RequireTreeRead();
        app.MapGet("/api/repositories/list", ListRepositoriesAsync).RequireTreeRead();
        app.MapGet("/api/files/list", ListFilesAsync).RequireTreeRead();
        app.MapGet("/api/files/list/repositories", ListFileRepositoriesAsync).RequireTreeRead();
        app.MapGet("/api/files/list/sources", ListFileSourcesAsync).RequireTreeRead();
        app.MapGet("/api/research-notes/list", ListResearchNotesAsync).RequireTreeRead();
        return app;
    }

    // The newest citations, or with q the newest citations whose source title or one of whose names contains it; with
    // personId, only those with a name linked to that person.
    private static async Task<IResult> CitationsAsync(ClaimsPrincipal user, BrowseService browse, string? q, int? limit, Guid? personId, CancellationToken ct) =>
        Results.Ok(await browse.CitationsAsync(ActorClaims.ToReadActor(user), q, limit ?? DefaultLimit, ct, personId));

    // The persons added last.
    private static async Task<IResult> RecentPersonsAsync(ClaimsPrincipal user, BrowseService browse, int? limit, CancellationToken ct) =>
        Results.Ok(await browse.RecentPersonsAsync(ActorClaims.ToReadActor(user), limit ?? DefaultLimit, ct));

    // The people list: searched, filtered, sorted and paged as PersonListQuery.Parse reads the address.
    private static async Task<IResult> ListPersonsAsync(ClaimsPrincipal user, PersonListService people, HttpRequest request, CancellationToken ct) =>
        Results.Ok(await people.ListAsync(ActorClaims.ToReadActor(user), PersonListQuery.Parse(ListParameters.Of(request)), ct));

    // The surnames a surname filter on the people list can pick from, under the list's other filters, narrowed by find.
    private static async Task<IResult> ListSurnamesAsync(ClaimsPrincipal user, PersonListService people, HttpRequest request, CancellationToken ct)
    {
        Dictionary<string, string[]> parameters = ListParameters.Of(request);
        return Results.Ok(await people.SurnamesAsync(
            ActorClaims.ToReadActor(user), PersonListQuery.Parse(parameters), PersonListQuery.ParseFind(parameters), ct));
    }

    private static async Task<IResult> ListCitationsAsync(ClaimsPrincipal user, CitationListService citations, HttpRequest request, CancellationToken ct) =>
        Results.Ok(await citations.ListAsync(ActorClaims.ToReadActor(user), CitationListQuery.Parse(ListParameters.Of(request)), ct));

    private static async Task<IResult> ListCitationSourcesAsync(ClaimsPrincipal user, CitationListService citations, HttpRequest request, CancellationToken ct)
    {
        Dictionary<string, string[]> parameters = ListParameters.Of(request);
        return Results.Ok(await citations.SourcesAsync(
            ActorClaims.ToReadActor(user), CitationListQuery.Parse(parameters), ListQuery.ParseFind(parameters), ct));
    }

    private static async Task<IResult> ListCitationRepositoriesAsync(ClaimsPrincipal user, CitationListService citations, HttpRequest request, CancellationToken ct)
    {
        Dictionary<string, string[]> parameters = ListParameters.Of(request);
        return Results.Ok(await citations.RepositoriesAsync(
            ActorClaims.ToReadActor(user), CitationListQuery.Parse(parameters), ListQuery.ParseFind(parameters), ct));
    }

    private static async Task<IResult> ListPlacesAsync(ClaimsPrincipal user, PlaceListService places, HttpRequest request, CancellationToken ct) =>
        Results.Ok(await places.ListAsync(ActorClaims.ToReadActor(user), PlaceListQuery.Parse(ListParameters.Of(request)), ct));

    private static async Task<IResult> ListPlaceParentsAsync(ClaimsPrincipal user, PlaceListService places, HttpRequest request, CancellationToken ct)
    {
        Dictionary<string, string[]> parameters = ListParameters.Of(request);
        return Results.Ok(await places.ParentsAsync(
            ActorClaims.ToReadActor(user), PlaceListQuery.Parse(parameters), ListQuery.ParseFind(parameters), ct));
    }

    private static async Task<IResult> ListSourcesAsync(ClaimsPrincipal user, SourceListService sources, HttpRequest request, CancellationToken ct) =>
        Results.Ok(await sources.ListAsync(ActorClaims.ToReadActor(user), SourceListQuery.Parse(ListParameters.Of(request)), ct));

    private static async Task<IResult> ListSourceRepositoriesAsync(ClaimsPrincipal user, SourceListService sources, HttpRequest request, CancellationToken ct)
    {
        Dictionary<string, string[]> parameters = ListParameters.Of(request);
        return Results.Ok(await sources.RepositoriesAsync(
            ActorClaims.ToReadActor(user), SourceListQuery.Parse(parameters), ListQuery.ParseFind(parameters), ct));
    }

    private static async Task<IResult> ListRepositoriesAsync(ClaimsPrincipal user, RepositoryListService repositories, HttpRequest request, CancellationToken ct) =>
        Results.Ok(await repositories.ListAsync(ActorClaims.ToReadActor(user), RepositoryListQuery.Parse(ListParameters.Of(request)), ct));

    private static async Task<IResult> ListFilesAsync(ClaimsPrincipal user, FileListService files, HttpRequest request, CancellationToken ct) =>
        Results.Ok(await files.ListAsync(ActorClaims.ToReadActor(user), FileListQuery.Parse(ListParameters.Of(request)), ct));

    private static async Task<IResult> ListFileRepositoriesAsync(ClaimsPrincipal user, FileListService files, HttpRequest request, CancellationToken ct)
    {
        Dictionary<string, string[]> parameters = ListParameters.Of(request);
        return Results.Ok(await files.RepositoriesAsync(
            ActorClaims.ToReadActor(user), FileListQuery.Parse(parameters), ListQuery.ParseFind(parameters), ct));
    }

    private static async Task<IResult> ListFileSourcesAsync(ClaimsPrincipal user, FileListService files, HttpRequest request, CancellationToken ct)
    {
        Dictionary<string, string[]> parameters = ListParameters.Of(request);
        return Results.Ok(await files.SourcesAsync(
            ActorClaims.ToReadActor(user), FileListQuery.Parse(parameters), ListQuery.ParseFind(parameters), ct));
    }

    private static async Task<IResult> ListResearchNotesAsync(ClaimsPrincipal user, ResearchNoteListService notes, HttpRequest request, CancellationToken ct) =>
        Results.Ok(await notes.ListAsync(ActorClaims.ToReadActor(user), ResearchNoteListQuery.Parse(ListParameters.Of(request)), ct));

    // With externalIdSystem and externalId in place of q, the person who carries that external ID.
    private static async Task<IResult> SearchAsync(
        ClaimsPrincipal user, SearchService search, string? q, string? kind, int? limit, string? externalIdSystem, string? externalId, CancellationToken ct)
    {
        NewExternalId? carried = externalIdSystem is null && externalId is null ? null : new NewExternalId(externalIdSystem ?? "", externalId ?? "");
        return Results.Ok(await search.SearchAsync(
            ActorClaims.ToReadActor(user), kind ?? "person", carried is null ? q ?? "" : q, limit ?? DefaultLimit, ct, externalId: carried));
    }

    // What a text finds in every kind, each kind's group as its own search or list answers it.
    private static async Task<IResult> SearchAllAsync(ClaimsPrincipal user, SearchService search, string? q, int? limit, CancellationToken ct) =>
        Results.Ok(await search.SearchAllAsync(ActorClaims.ToReadActor(user), q ?? "", limit ?? DefaultLimit, ct));
}