using Kapwa.Core.Model;
using Kapwa.Core.Reads;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Writes;

public partial class TreeWrites
{
    public async Task<Guid> CreatePlaceAsync(string name, Guid? parentPlace, string? notes, decimal? latitude, decimal? longitude, CancellationToken ct)
    {
        RequireRun();
        CheckPlace(name, notes, latitude, longitude);

        Guid? parentId = parentPlace is { } parentReference ? await ResolveAsync<Place>(parentReference, ct) : null;
        Place place = new()
        {
            CreatedAt = clock.GetUtcNow(),
            Name = name,
            ParentPlaceId = parentId,
            Notes = notes,
            Latitude = RoundCoordinate(latitude),
            Longitude = RoundCoordinate(longitude),
            SearchText = TextNormalizer.Normalize(name),
        };
        db.Places.Add(place);
        await db.SaveChangesAsync(ct);
        return place.Id;
    }

    public async Task UpdatePlaceAsync(Guid placeId, string name, Guid? parentPlace, string? notes, decimal? latitude, decimal? longitude, CancellationToken ct)
    {
        RequireRun();
        CheckPlace(name, notes, latitude, longitude);

        Place place = await LoadAsync<Place>(placeId, ct);
        Guid? parentId = parentPlace is { } parentReference ? await ResolveAsync<Place>(parentReference, ct) : null;
        await CheckParentAsync(place.Id, parentId, ct);
        string searchText = TextNormalizer.Normalize(name);
        if (await db.PlaceNames.AnyAsync(n => n.PlaceId == place.Id && n.SearchText == searchText, ct))
        {
            throw DuplicatePlaceName(name);
        }

        place.Name = name;
        place.SearchText = searchText;
        place.ParentPlaceId = parentId;
        place.Notes = notes;
        place.Latitude = RoundCoordinate(latitude);
        place.Longitude = RoundCoordinate(longitude);
        MarkUpdated(place);
        await db.SaveChangesAsync(ct);
    }

    public async Task<Guid> CreatePlaceNameAsync(Guid place, string name, int order, CancellationToken ct)
    {
        RequireRun();
        CheckRequiredText(name, TextLimits.Short, "A place name needs a name.");
        CheckNotNegative(order, "The order");

        Guid placeId = await ResolveAsync<Place>(place, ct);
        string searchText = TextNormalizer.Normalize(name);
        await CheckPlaceNameFreeAsync(placeId, name, searchText, null, ct);
        PlaceName placeName = new() { CreatedAt = clock.GetUtcNow(), PlaceId = placeId, Name = name, SearchText = searchText, Order = order };
        db.PlaceNames.Add(placeName);
        await db.SaveChangesAsync(ct);
        return placeName.Id;
    }

    public async Task UpdatePlaceNameAsync(Guid placeNameId, string name, int order, CancellationToken ct)
    {
        RequireRun();
        CheckRequiredText(name, TextLimits.Short, "A place name needs a name.");
        CheckNotNegative(order, "The order");

        PlaceName placeName = await LoadAsync<PlaceName>(placeNameId, ct);
        string searchText = TextNormalizer.Normalize(name);
        await CheckPlaceNameFreeAsync(placeName.PlaceId, name, searchText, placeName.Id, ct);
        placeName.Name = name;
        placeName.SearchText = searchText;
        placeName.Order = order;
        MarkUpdated(placeName);
        await db.SaveChangesAsync(ct);
    }

    public async Task MovePlaceNameAsync(Guid placeNameId, Guid place, int order, CancellationToken ct)
    {
        RequireRun();
        CheckNotNegative(order, "The order");

        PlaceName name = await LoadAsync<PlaceName>(placeNameId, ct);
        Guid placeId = await ResolveAsync<Place>(place, ct);
        await CheckPlaceNameFreeAsync(placeId, name.Name, name.SearchText, name.Id, ct);
        name.PlaceId = placeId;
        name.Order = order;
        MarkUpdated(name);
        await db.SaveChangesAsync(ct);
    }

    public async Task MoveFactPlaceAsync(Guid factId, Guid place, CancellationToken ct)
    {
        RequireRun();

        Fact fact = await LoadAsync<Fact>(factId, ct);
        Guid placeId = await ResolveAsync<Place>(place, ct);
        fact.PlaceId = placeId;
        MarkUpdated(fact);
        await db.SaveChangesAsync(ct);
    }

    public async Task MovePlaceAsync(Guid placeId, Guid parentPlace, CancellationToken ct)
    {
        RequireRun();

        Place place = await LoadAsync<Place>(placeId, ct);
        Guid parentId = await ResolveAsync<Place>(parentPlace, ct);
        await CheckParentAsync(place.Id, parentId, ct);
        place.ParentPlaceId = parentId;
        MarkUpdated(place);
        await db.SaveChangesAsync(ct);
    }

    public async Task MergePlaceAsync(Guid placeId, Guid into, CancellationToken ct)
    {
        RequireRun();

        Place place = await LoadAsync<Place>(placeId, ct);
        Guid intoId = await ResolveAsync<Place>(into, ct);
        if (intoId == place.Id || (await ReadQueries.PlacesUpFromAsync(db, intoId, ct)).Any(p => p.Id == place.Id))
        {
            throw new WriteRejectedException("invalid_merge", "A place cannot be merged into itself or into a place below it.");
        }

        if (await PlaceInUseAsync(place))
        {
            throw new WriteRejectedException("record_in_use", "The place is still used by other records and cannot be merged.");
        }

        place.MergedIntoPlaceId = intoId;
        place.DeletedAt = clock.GetUtcNow();
        MarkUpdated(place);
        await db.SaveChangesAsync(ct);
    }

    private static void CheckPlace(string name, string? notes, decimal? latitude, decimal? longitude)
    {
        CheckRequiredText(name, TextLimits.Short, "A place needs a name.");
        CheckText(notes, TextLimits.Notes);
        if (latitude is null != longitude is null)
        {
            throw new WriteRejectedException("invalid_value", "A place needs both a latitude and a longitude, or neither.");
        }

        if (latitude is < -90 or > 90)
        {
            throw new WriteRejectedException("invalid_value", "The latitude must be from -90 to 90 degrees.");
        }

        if (longitude is < -180 or > 180)
        {
            throw new WriteRejectedException("invalid_value", "The longitude must be from -180 to 180 degrees.");
        }
    }

    // Six decimal places, about a tenth of a metre, are what the columns hold.
    private static decimal? RoundCoordinate(decimal? degrees) =>
        degrees is { } value ? decimal.Round(value, 6, MidpointRounding.AwayFromZero) : null;

    // A place does not take a name it already has, ignoring case and accents: its main name or another of its other names.
    private async Task CheckPlaceNameFreeAsync(Guid placeId, string name, string searchText, Guid? exceptPlaceNameId, CancellationToken ct)
    {
        bool taken = await db.Places.AnyAsync(p => p.Id == placeId && p.SearchText == searchText, ct)
            || await db.PlaceNames.AnyAsync(n => n.PlaceId == placeId && n.SearchText == searchText && n.Id != exceptPlaceNameId, ct);
        if (taken)
        {
            throw DuplicatePlaceName(name);
        }
    }

    private static WriteRejectedException DuplicatePlaceName(string? name = null) =>
        new("duplicate_place_name", name is null ? "The place already has this name." : $"The place already has the name {name}.");

    // A place cannot sit under itself or under any place below it.
    private async Task CheckParentAsync(Guid placeId, Guid? parentId, CancellationToken ct)
    {
        if ((await ReadQueries.PlacesUpFromAsync(db, parentId, ct)).Any(p => p.Id == placeId))
        {
            throw new WriteRejectedException("invalid_parent", "A place cannot sit under itself or under a place below it.");
        }
    }
}
