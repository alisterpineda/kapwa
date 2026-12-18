using Kapwa.Core.Model;
using Kapwa.Core.Reads;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Writes;

public partial class TreeWrites
{
    public async Task<Guid> CreatePersonAsync(string sex, string? notes, CancellationToken ct)
    {
        RequireRun();
        CheckPerson(sex, notes);

        Person person = new() { CreatedAt = clock.GetUtcNow(), Sex = sex, Notes = notes };
        db.Persons.Add(person);
        await db.SaveChangesAsync(ct);
        return person.Id;
    }

    public async Task UpdatePersonAsync(Guid personId, string sex, string? notes, CancellationToken ct)
    {
        RequireRun();
        CheckPerson(sex, notes);

        Person person = await LoadAsync<Person>(personId, ct);
        person.Sex = sex;
        person.Notes = notes;
        MarkUpdated(person);
        await db.SaveChangesAsync(ct);
    }

    // Sets the person's photo, or clears it when the key is null.
    public async Task SetPersonPhotoAsync(Guid personId, string? key, Guid? fromMediaId, Guid? fromCitationImageId, PhotoFrameView? frame, CancellationToken ct)
    {
        RequireRun();

        Person person = await LoadAsync<Person>(personId, ct);
        person.PhotoKey = key;
        person.PhotoFromMediaId = key is null ? null : fromMediaId;
        person.PhotoFromCitationImageId = key is null ? null : fromCitationImageId;
        person.PhotoFrameLeft = key is null ? null : frame?.Left;
        person.PhotoFrameTop = key is null ? null : frame?.Top;
        person.PhotoFrameWidth = key is null ? null : frame?.Width;
        person.PhotoFrameHeight = key is null ? null : frame?.Height;
        MarkUpdated(person);
        await db.SaveChangesAsync(ct);
    }

    public async Task UpdatePersonNameAsync(Guid personNameId, string nameAsWritten, int order, string? sortKey, CancellationToken ct)
    {
        RequireRun();
        CheckPersonName(nameAsWritten, order, sortKey);

        PersonName name = await LoadAsync<PersonName>(personNameId, ct);
        SetPersonNameText(name, nameAsWritten, sortKey);
        name.Order = order;
        MarkUpdated(name);
        await db.SaveChangesAsync(ct);
    }

    public async Task<Guid> CreatePersonNameAsync(Guid person, string nameAsWritten, int order, string? sortKey, CancellationToken ct)
    {
        RequireRun();
        CheckPersonName(nameAsWritten, order, sortKey);

        Guid personId = await ResolveAsync<Person>(person, ct);
        PersonName name = new() { CreatedAt = clock.GetUtcNow(), PersonId = personId, NameAsWritten = nameAsWritten, Order = order };
        SetPersonNameText(name, nameAsWritten, sortKey);
        db.PersonNames.Add(name);
        await db.SaveChangesAsync(ct);
        return name.Id;
    }

    public async Task<Guid> CreateNamePartAsync(Guid personName, int position, string type, string value, CancellationToken ct)
    {
        RequireRun();
        CheckMember(type, Vocabulary.NamePartTypes, "invalid_value", "The name part type");
        CheckRequiredText(value, TextLimits.Short, "A name part needs a value.");
        CheckNotNegative(position, "The position");

        Guid nameId = await ResolveAsync<PersonName>(personName, ct);
        NamePart part = new() { CreatedAt = clock.GetUtcNow(), PersonNameId = nameId, Position = position, Type = type, Value = value, SearchText = TextNormalizer.Normalize(value) };
        db.NameParts.Add(part);
        await db.SaveChangesAsync(ct);
        return part.Id;
    }

    public async Task<Guid> CreatePlaceAsync(string name, Guid? parentPlace, string? notes, CancellationToken ct)
    {
        RequireRun();
        CheckPlace(name, notes);

        Guid? parentId = parentPlace is { } parentReference ? await ResolveAsync<Place>(parentReference, ct) : null;
        Place place = new() { CreatedAt = clock.GetUtcNow(), Name = name, ParentPlaceId = parentId, Notes = notes, SearchText = TextNormalizer.Normalize(name) };
        db.Places.Add(place);
        await db.SaveChangesAsync(ct);
        return place.Id;
    }

    public async Task UpdatePlaceAsync(Guid placeId, string name, Guid? parentPlace, string? notes, CancellationToken ct)
    {
        RequireRun();
        CheckPlace(name, notes);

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

    public async Task<Guid> CreateFactAsync(string type, string? value, string? date, Guid? place, int order, string? notes, CancellationToken ct)
    {
        RequireRun();
        CheckMember(type, Vocabulary.FactTypes, "unknown_type", "The fact type");
        CheckText(value, TextLimits.Long);
        CheckFactValue(type, value);
        CheckDate(date);
        CheckNotNegative(order, "The order");
        CheckText(notes, TextLimits.Notes);

        Guid? placeId = place is { } placeReference ? await ResolveAsync<Place>(placeReference, ct) : null;
        Fact fact = new()
        {
            CreatedAt = clock.GetUtcNow(),
            Type = type,
            Value = value,
            PlaceId = placeId,
            Order = order,
            Notes = notes,
        };
        SetDate(fact, date);
        db.Facts.Add(fact);
        await db.SaveChangesAsync(ct);
        return fact.Id;
    }

    public async Task UpdateFactAsync(Guid factId, string? value, string? date, Guid? place, string? notes, CancellationToken ct)
    {
        RequireRun();
        CheckText(value, TextLimits.Long);
        CheckDate(date);
        CheckText(notes, TextLimits.Notes);

        Fact fact = await LoadAsync<Fact>(factId, ct);
        CheckFactValue(fact.Type, value);

        Guid? placeId = place is { } placeReference ? await ResolveAsync<Place>(placeReference, ct) : null;
        fact.Value = value;
        fact.PlaceId = placeId;
        fact.Notes = notes;
        SetDate(fact, date);
        MarkUpdated(fact);
        await db.SaveChangesAsync(ct);
    }

    public async Task UpdateFactOrderAsync(Guid factId, int order, CancellationToken ct)
    {
        RequireRun();
        CheckNotNegative(order, "The order");

        Fact fact = await LoadAsync<Fact>(factId, ct);
        fact.Order = order;
        MarkUpdated(fact);
        await db.SaveChangesAsync(ct);
    }

    public async Task<Guid> CreateFactParticipantAsync(Guid fact, Guid person, string role, string? roleAsWritten, CancellationToken ct)
    {
        RequireRun();
        CheckMember(role, Vocabulary.Roles, "unknown_role", "The role");
        CheckText(roleAsWritten, TextLimits.Short);

        Guid factId = await ResolveAsync<Fact>(fact, ct);
        Guid personId = await ResolveAsync<Person>(person, ct);
        FactParticipant participant = new()
        {
            CreatedAt = clock.GetUtcNow(),
            FactId = factId,
            PersonId = personId,
            Role = role,
            RoleAsWritten = roleAsWritten,
        };
        db.FactParticipants.Add(participant);
        await db.SaveChangesAsync(ct);
        return participant.Id;
    }

    public async Task<Guid> CreateRelationshipAsync(
        Guid fromPerson, Guid toPerson, string relationshipType, string? status, int order, string? notes, CancellationToken ct)
    {
        RequireRun();
        CheckRelationshipValues(relationshipType, status);
        CheckNotNegative(order, "The order");
        CheckText(notes, TextLimits.Notes);

        Guid fromPersonId = await ResolveAsync<Person>(fromPerson, ct);
        Guid toPersonId = await ResolveAsync<Person>(toPerson, ct);
        if (fromPersonId == toPersonId)
        {
            throw new WriteRejectedException("invalid_relationship", "A relationship needs two different persons.");
        }

        Relationship relationship = new()
        {
            CreatedAt = clock.GetUtcNow(),
            FromPersonId = fromPersonId,
            ToPersonId = toPersonId,
            RelationshipType = relationshipType,
            Status = status,
            Order = order,
            Notes = notes,
        };
        db.Relationships.Add(relationship);
        await db.SaveChangesAsync(ct);
        return relationship.Id;
    }

    public async Task UpdateRelationshipAsync(Guid relationshipId, string relationshipType, string? status, string? notes, CancellationToken ct)
    {
        RequireRun();
        CheckText(notes, TextLimits.Notes);

        Relationship relationship = await LoadAsync<Relationship>(relationshipId, ct);
        CheckRelationshipValues(relationshipType, status);
        relationship.RelationshipType = relationshipType;
        relationship.Status = status;
        relationship.Notes = notes;
        MarkUpdated(relationship);
        await db.SaveChangesAsync(ct);
    }

    // A relationship's type and its status, which may be left out.
    private static void CheckRelationshipValues(string relationshipType, string? status)
    {
        CheckMember(relationshipType, Vocabulary.RelationshipTypes, "invalid_value", "The relationship type");
        if (status is not null)
        {
            CheckMember(status, Vocabulary.RelationshipStatuses, "invalid_value", "The relationship status");
        }
    }

    // A type that takes no value refuses one; a type with fixed terms accepts only those.
    private static void CheckFactValue(string type, string? value)
    {
        FactTypeDefinition? definition = Vocabulary.FactTypeDefinitionOf(type);
        string name = type.Replace('_', ' ');
        if (definition is { TakesValue: false })
        {
            if (!string.IsNullOrEmpty(value))
            {
                throw new WriteRejectedException("invalid_value", $"A {name} fact takes no value.");
            }

            return;
        }

        if (definition?.ValueTerms is { } terms)
        {
            CheckMember(value ?? string.Empty, terms, "invalid_value", $"The {name}");
        }
    }

    private static void CheckPerson(string sex, string? notes)
    {
        CheckMember(sex, Vocabulary.Sexes, "invalid_value", "The sex");
        CheckText(notes, TextLimits.Notes);
    }

    private static void CheckPlace(string name, string? notes)
    {
        CheckRequiredText(name, TextLimits.Short, "A place needs a name.");
        CheckText(notes, TextLimits.Notes);
    }

    private static void CheckPersonName(string nameAsWritten, int order, string? sortKey)
    {
        CheckRequiredText(nameAsWritten, TextLimits.Short, "A person needs a name as written.");

        CheckNotNegative(order, "The order");
        CheckText(sortKey, TextLimits.Short);
    }

    // Writes a name's spelling with the text it is searched by; the sort key is the normalized spelling unless one is given.
    private static void SetPersonNameText(PersonName name, string nameAsWritten, string? sortKey)
    {
        name.NameAsWritten = nameAsWritten;
        name.SearchText = TextNormalizer.Normalize(nameAsWritten);
        name.SortKey = sortKey ?? name.SearchText;
    }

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
