using Kapwa.Core.Dates;
using Kapwa.Core.Model;
using Kapwa.Core.Reads;
using Kapwa.Core.Writes;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Batches;

public partial class BatchExecutor
{

    private static void ValidateConclusions(BatchOperation operation)
    {
        switch (operation)
        {
            case CreatePersonOperation person:
                CheckPerson(person.Sex, person.LivingStatus);
                break;
            case UpdatePersonOperation person:
                CheckPerson(person.Sex, person.LivingStatus);
                break;
            case UpdatePersonNameOperation name:
                CheckPersonName(name.NameAsWritten, name.Order, name.SortKey);
                break;
            case CreatePersonNameOperation name:
                CheckPersonName(name.NameAsWritten, name.Order, name.SortKey);
                break;
            case CreateNamePartOperation part:
                CheckMember(part.Type, Vocabulary.NamePartTypes, "invalid_value", "The name part type");
                CheckRequiredText(part.Value, TextLimits.Short, "A name part needs a value.");

                CheckNotNegative(part.Position, "The position");
                break;
            case CreatePlaceOperation place:
                CheckRequiredText(place.Name, TextLimits.Short, "A place needs a name.");

                break;
            case UpdatePlaceOperation place:
                CheckRequiredText(place.Name, TextLimits.Short, "A place needs a name.");

                break;
            case CreatePlaceNameOperation name:
                CheckRequiredText(name.Name, TextLimits.Short, "A place name needs a name.");
                CheckNotNegative(name.Order, "The order");
                break;
            case UpdatePlaceNameOperation name:
                CheckRequiredText(name.Name, TextLimits.Short, "A place name needs a name.");
                CheckNotNegative(name.Order, "The order");
                break;
            case MovePlaceNameOperation name:
                CheckNotNegative(name.Order, "The order");
                break;
            case CreateFactOperation fact:
                CheckMember(fact.Type, Vocabulary.FactTypes, "unknown_type", "The fact type");
                CheckText(fact.Value, TextLimits.Long);
                CheckFactValue(fact.Type, fact.Value);
                CheckDate(fact.Date);
                CheckNotNegative(fact.Order, "The order");
                CheckText(fact.Notes, TextLimits.Notes);
                break;
            case UpdateFactOperation fact:
                CheckText(fact.Value, TextLimits.Long);
                CheckDate(fact.Date);
                CheckText(fact.Notes, TextLimits.Notes);
                break;
            case UpdateFactOrderOperation fact:
                CheckNotNegative(fact.Order, "The order");
                break;
            case CreateFactParticipantOperation participant:
                CheckMember(participant.Role, Vocabulary.Roles, "unknown_role", "The role");
                CheckText(participant.RoleAsWritten, TextLimits.Short);
                break;
            case CreateRelationshipOperation relationship:
                CheckRelationshipValues(relationship.RelationshipType, relationship.Status);
                CheckNotNegative(relationship.Order, "The order");
                CheckText(relationship.Notes, TextLimits.Notes);
                break;
            case UpdateRelationshipOperation relationship:
                CheckText(relationship.Notes, TextLimits.Notes);
                break;
        }
    }

    // A relationship's type and status; a status is required.
    private static void CheckRelationshipValues(string relationshipType, string? status)
    {
        CheckMember(relationshipType, Vocabulary.RelationshipTypes, "invalid_value", "The relationship type");
        if (status is null)
        {
            throw new BatchRejectedException("invalid_value", "A relationship needs a status.");
        }

        CheckMember(status, Vocabulary.RelationshipStatuses, "invalid_value", "The relationship status");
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
                throw new BatchRejectedException("invalid_value", $"A {name} fact takes no value.");
            }

            return;
        }

        if (definition?.ValueTerms is { } terms)
        {
            CheckMember(value ?? string.Empty, terms, "invalid_value", $"The {name}");
        }
    }

    private static void CheckPerson(string sex, string livingStatus)
    {
        CheckMember(sex, Vocabulary.Sexes, "invalid_value", "The sex");
        CheckMember(livingStatus, Vocabulary.LivingStatuses, "invalid_value", "The living status");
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

    private async Task<Applied> ApplyConclusionAsync(BatchOperation operation, BatchState state, CancellationToken ct)
    {
        DateTimeOffset now = clock.GetUtcNow();
        switch (operation)
        {
            case CreatePersonOperation create:
                {
                    Person person = new() { CreatedAt = now, Sex = create.Sex, LivingStatus = create.LivingStatus };
                    db.Persons.Add(person);
                    return Created(person);
                }

            case UpdatePersonOperation update:
                {
                    Person person = await LoadAsync<Person>(update.Person, state, ct);
                    person.Sex = update.Sex;
                    person.LivingStatus = update.LivingStatus;
                    if (update.PortraitMediaId is { } portraitId && portraitId != person.PortraitMediaId)
                    {
                        bool onNamingCitation = await ReadQueries.PortraitChoices(db, person.Id).AnyAsync(m => m.Id == portraitId, ct);
                        if (!onNamingCitation)
                        {
                            throw new BatchRejectedException("invalid_value", "The photo must be an image on a citation that names this person.");
                        }
                    }

                    person.PortraitMediaId = update.PortraitMediaId;
                    return Updated(person);
                }

            case UpdatePersonNameOperation update:
                {
                    PersonName name = await LoadAsync<PersonName>(update.PersonName, state, ct);
                    SetPersonNameText(name, update.NameAsWritten, update.SortKey);
                    name.Order = update.Order;
                    return Updated(name);
                }

            case CreatePersonNameOperation create:
                {
                    Guid personId = await ResolveAsync<Person>(create.Person, state, ct);
                    PersonName name = new() { CreatedAt = now, PersonId = personId, NameAsWritten = create.NameAsWritten, Order = create.Order };
                    SetPersonNameText(name, create.NameAsWritten, create.SortKey);
                    db.PersonNames.Add(name);
                    return Created(name);
                }

            case CreateNamePartOperation create:
                {
                    Guid nameId = await ResolveAsync<PersonName>(create.PersonName, state, ct);
                    NamePart part = new() { CreatedAt = now, PersonNameId = nameId, Position = create.Position, Type = create.Type, Value = create.Value };
                    db.NameParts.Add(part);
                    return Created(part);
                }

            case CreatePlaceOperation create:
                {
                    Guid? parentId = create.ParentPlace is { } parentReference ? await ResolveAsync<Place>(parentReference, state, ct) : null;
                    Place place = new() { CreatedAt = now, Name = create.Name, ParentPlaceId = parentId, SearchText = TextNormalizer.Normalize(create.Name) };
                    db.Places.Add(place);
                    return Created(place);
                }

            case UpdatePlaceOperation update:
                {
                    Place place = await LoadAsync<Place>(update.Place, state, ct);
                    Guid? parentId = update.ParentPlace is { } parentReference ? await ResolveAsync<Place>(parentReference, state, ct) : null;
                    await CheckParentAsync(place.Id, parentId, ct);
                    string searchText = TextNormalizer.Normalize(update.Name);
                    if (await db.PlaceNames.AnyAsync(n => n.PlaceId == place.Id && n.SearchText == searchText, ct))
                    {
                        throw DuplicatePlaceName(update.Name);
                    }

                    place.Name = update.Name;
                    place.SearchText = searchText;
                    place.ParentPlaceId = parentId;
                    return Updated(place);
                }

            case CreatePlaceNameOperation create:
                {
                    Guid placeId = await ResolveAsync<Place>(create.Place, state, ct);
                    string searchText = TextNormalizer.Normalize(create.Name);
                    await CheckPlaceNameFreeAsync(placeId, create.Name, searchText, null, ct);
                    PlaceName name = new() { CreatedAt = now, PlaceId = placeId, Name = create.Name, SearchText = searchText, Order = create.Order };
                    db.PlaceNames.Add(name);
                    return Created(name);
                }

            case UpdatePlaceNameOperation update:
                {
                    PlaceName name = await LoadAsync<PlaceName>(update.PlaceName, state, ct);
                    string searchText = TextNormalizer.Normalize(update.Name);
                    await CheckPlaceNameFreeAsync(name.PlaceId, update.Name, searchText, name.Id, ct);
                    name.Name = update.Name;
                    name.SearchText = searchText;
                    name.Order = update.Order;
                    return Updated(name);
                }

            case MovePlaceNameOperation move:
                {
                    PlaceName name = await LoadAsync<PlaceName>(move.PlaceName, state, ct);
                    Guid placeId = await ResolveAsync<Place>(move.Place, state, ct);
                    await CheckPlaceNameFreeAsync(placeId, name.Name, name.SearchText, name.Id, ct);
                    name.PlaceId = placeId;
                    name.Order = move.Order;
                    return Updated(name);
                }

            case MoveFactPlaceOperation move:
                {
                    Fact fact = await LoadAsync<Fact>(move.Fact, state, ct);
                    Guid placeId = await ResolveAsync<Place>(move.Place, state, ct);
                    fact.PlaceId = placeId;
                    return Updated(fact);
                }

            case MovePlaceOperation move:
                {
                    Place place = await LoadAsync<Place>(move.Place, state, ct);
                    Guid parentId = await ResolveAsync<Place>(move.ParentPlace, state, ct);
                    await CheckParentAsync(place.Id, parentId, ct);
                    place.ParentPlaceId = parentId;
                    return Updated(place);
                }

            case MergePlaceOperation merge:
                {
                    Place place = await LoadAsync<Place>(merge.Place, state, ct);
                    Guid intoId = await ResolveAsync<Place>(merge.Into, state, ct);
                    if (intoId == place.Id || (await ReadQueries.PlacesUpFromAsync(db, intoId, ct)).Any(p => p.Id == place.Id))
                    {
                        throw new BatchRejectedException("invalid_merge", "A place cannot be merged into itself or into a place below it.");
                    }

                    if (await PlaceInUseAsync(place))
                    {
                        throw new BatchRejectedException("record_in_use", "The place is still used by other records and cannot be merged.");
                    }

                    place.MergedIntoPlaceId = intoId;
                    place.DeletedAt = now;
                    return Updated(place);
                }

            case CreateFactOperation create:
                {
                    Guid? placeId = create.Place is { } placeReference ? await ResolveAsync<Place>(placeReference, state, ct) : null;
                    Fact fact = new()
                    {
                        CreatedAt = now,
                        Type = create.Type,
                        Value = create.Value,
                        PlaceId = placeId,
                        Order = create.Order,
                        Notes = create.Notes,
                    };
                    SetDate(fact, create.Date);
                    db.Facts.Add(fact);
                    return Created(fact);
                }

            case UpdateFactOperation update:
                {
                    Fact fact = await LoadAsync<Fact>(update.Fact, state, ct);
                    CheckFactValue(fact.Type, update.Value);

                    Guid? placeId = update.Place is { } placeReference ? await ResolveAsync<Place>(placeReference, state, ct) : null;
                    fact.Value = update.Value;
                    fact.PlaceId = placeId;
                    fact.Notes = update.Notes;
                    SetDate(fact, update.Date);
                    return Updated(fact);
                }

            case UpdateFactOrderOperation update:
                {
                    Fact fact = await LoadAsync<Fact>(update.Fact, state, ct);
                    fact.Order = update.Order;
                    return Updated(fact);
                }

            case CreateFactParticipantOperation create:
                {
                    Guid factId = await ResolveAsync<Fact>(create.Fact, state, ct);
                    Guid personId = await ResolveAsync<Person>(create.Person, state, ct);
                    FactParticipant participant = new()
                    {
                        CreatedAt = now,
                        FactId = factId,
                        PersonId = personId,
                        Role = create.Role,
                        RoleAsWritten = create.RoleAsWritten,
                    };
                    db.FactParticipants.Add(participant);
                    return Created(participant);
                }

            case CreateRelationshipOperation create:
                {
                    Guid fromPersonId = await ResolveAsync<Person>(create.FromPerson, state, ct);
                    Guid toPersonId = await ResolveAsync<Person>(create.ToPerson, state, ct);
                    if (fromPersonId == toPersonId)
                    {
                        throw new BatchRejectedException("invalid_relationship", "A relationship needs two different persons.");
                    }

                    Relationship relationship = new()
                    {
                        CreatedAt = now,
                        FromPersonId = fromPersonId,
                        ToPersonId = toPersonId,
                        RelationshipType = create.RelationshipType,
                        Status = create.Status,
                        Order = create.Order,
                        Notes = create.Notes,
                    };
                    db.Relationships.Add(relationship);
                    return Created(relationship);
                }

            case UpdateRelationshipOperation update:
                {
                    Relationship relationship = await LoadAsync<Relationship>(update.Relationship, state, ct);
                    CheckRelationshipValues(update.RelationshipType, update.Status);
                    relationship.RelationshipType = update.RelationshipType;
                    relationship.Status = update.Status;
                    relationship.Notes = update.Notes;
                    return Updated(relationship);
                }

            default:
                return await ApplyLinkAsync(operation, state, ct);
        }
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

    private static BatchRejectedException DuplicatePlaceName(string? name = null) =>
        new("duplicate_place_name", name is null ? "The place already has this name." : $"The place already has the name {name}.");


    // A place cannot sit under itself or under any place below it.
    private async Task CheckParentAsync(Guid placeId, Guid? parentId, CancellationToken ct)
    {
        if ((await ReadQueries.PlacesUpFromAsync(db, parentId, ct)).Any(p => p.Id == placeId))
        {
            throw new BatchRejectedException("invalid_parent", "A place cannot sit under itself or under a place below it.");
        }
    }
}