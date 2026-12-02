using Kapwa.Core.Dates;
using Kapwa.Core.Model;

namespace Kapwa.Core.Batches;

public partial class BatchExecutor
{
    internal const string PersonRecordType = "person";
    private const string PersonNameRecordType = "person_name";
    private const string FactRecordType = "fact";
    private const string FactParticipantRecordType = "fact_participant";
    private const string RelationshipRecordType = "relationship";

    private static void ValidateConclusions(BatchOperation operation)
    {
        switch (operation)
        {
            case CreatePersonOperation person:
                CheckMember(person.Sex, Vocabulary.Sexes, "invalid_value", "The sex");
                CheckMember(person.LivingStatus, Vocabulary.LivingStatuses, "invalid_value", "The living status");
                break;
            case CreatePersonNameOperation name:
                CheckRequiredText(name.NameAsWritten, TextLimits.Short, "A person needs a name as written.");

                CheckNotNegative(name.Order, "The order");
                CheckText(name.SortKey, TextLimits.Short);
                break;
            case CreateNamePartOperation part:
                CheckMember(part.Type, Vocabulary.NamePartTypes, "invalid_value", "The name part type");
                CheckRequiredText(part.Value, TextLimits.Short, "A name part needs a value.");

                CheckNotNegative(part.Position, "The position");
                break;
            case CreatePlaceOperation place:
                CheckRequiredText(place.Name, TextLimits.Short, "A place needs a name.");

                break;
            case CreateFactOperation fact:
                CheckMember(fact.Type, Vocabulary.FactTypes, "unknown_type", "The fact type");
                CheckText(fact.Value, TextLimits.Long);
                if (fact.Type == Vocabulary.MaritalStatus)
                {
                    CheckMember(fact.Value ?? string.Empty, Vocabulary.MaritalStatuses, "invalid_value", "The marital status");
                }

                CheckText(fact.DateAsWritten, TextLimits.Short);
                CheckText(fact.PlaceAsWritten, TextLimits.Short);
                CheckDate(fact.Date);
                CheckNotNegative(fact.Order, "The order");
                break;
            case UpdateFactOperation fact:
                CheckText(fact.Value, TextLimits.Long);
                CheckText(fact.DateAsWritten, TextLimits.Short);
                CheckText(fact.PlaceAsWritten, TextLimits.Short);
                CheckDate(fact.Date);
                break;
            case CreateFactParticipantOperation participant:
                CheckMember(participant.Role, Vocabulary.Roles, "unknown_role", "The role");
                CheckText(participant.RoleAsWritten, TextLimits.Short);
                break;
            case CreateRelationshipOperation relationship:
                CheckMember(relationship.Kind, Vocabulary.RelationshipKinds, "invalid_value", "The relationship kind");
                CheckRelationshipValues(relationship.Kind, relationship.RelationshipType, relationship.Status);
                CheckNotNegative(relationship.Order, "The order");
                break;
        }
    }

    // A relationship's type and status as its kind allows them.
    private static void CheckRelationshipValues(string kind, string relationshipType, string? status)
    {
        CheckMember(
            relationshipType,
            Vocabulary.RelationshipTypesOf(kind),
            "invalid_value",
            kind == Vocabulary.Couple ? "The couple type" : "The relationship type");
        if (kind == Vocabulary.Couple)
        {
            if (status is not null)
            {
                throw new BatchRejectedException("invalid_value", "A couple relationship has no status.");
            }
        }
        else
        {
            if (status is null)
            {
                throw new BatchRejectedException("invalid_value", "A parent_child relationship needs a status.");
            }

            CheckMember(status, Vocabulary.RelationshipStatuses, "invalid_value", "The relationship status");
        }
    }

    private static object FactValues(Fact fact) =>
        new
        {
            type = fact.Type,
            value = fact.Value,
            dateAsWritten = fact.DateAsWritten,
            placeAsWritten = fact.PlaceAsWritten,
            placeId = fact.PlaceId,
            order = fact.Order,
            date = fact.Date,
            sortDate = fact.SortDate,
            sortDateEnd = fact.SortDateEnd,
            dateQualifier = fact.DateQualifier,
            calendar = fact.Calendar,
        };

    private static object RelationshipValues(Relationship relationship) =>
        new { kind = relationship.Kind, fromPersonId = relationship.FromPersonId, toPersonId = relationship.ToPersonId, relationshipType = relationship.RelationshipType, status = relationship.Status, order = relationship.Order };

    private async Task<Applied> ApplyConclusionAsync(BatchOperation operation, BatchState state, CancellationToken ct)
    {
        DateTimeOffset now = clock.GetUtcNow();
        switch (operation)
        {
            case CreatePersonOperation create:
                {
                    Person person = new() { TreeId = state.TreeId, CreatedAt = now, Sex = create.Sex, LivingStatus = create.LivingStatus };
                    db.Persons.Add(person);
                    return Created(PersonRecordType, person.Id, new { sex = person.Sex, livingStatus = person.LivingStatus });
                }

            case CreatePersonNameOperation create:
                {
                    Guid personId = await ResolveAsync<Person>(create.Person, state, ct);
                    PersonName name = new() { TreeId = state.TreeId, CreatedAt = now, PersonId = personId, NameAsWritten = create.NameAsWritten, Order = create.Order };
                    string searchText = TextNormalizer.Normalize(create.NameAsWritten);
                    name.SearchText = searchText;
                    name.SortKey = create.SortKey ?? searchText;
                    db.PersonNames.Add(name);
                    return Created(PersonNameRecordType, name.Id, new { personId, nameAsWritten = name.NameAsWritten, order = name.Order, sortKey = name.SortKey });
                }

            case CreateNamePartOperation create:
                {
                    Guid nameId = await ResolveAsync<PersonName>(create.PersonName, state, ct);
                    NamePart part = new() { TreeId = state.TreeId, CreatedAt = now, PersonNameId = nameId, Position = create.Position, Type = create.Type, Value = create.Value };
                    db.NameParts.Add(part);
                    return Created(NamePartRecordType, part.Id, new { personNameId = nameId, position = part.Position, type = part.Type, value = part.Value });
                }

            case CreatePlaceOperation create:
                {
                    Guid? parentId = create.ParentPlace is { } parentReference ? await ResolveAsync<Place>(parentReference, state, ct) : null;
                    Place place = new() { TreeId = state.TreeId, CreatedAt = now, Name = create.Name, ParentPlaceId = parentId, SearchText = TextNormalizer.Normalize(create.Name) };
                    db.Places.Add(place);
                    return Created(PlaceRecordType, place.Id, new { name = place.Name, parentPlaceId = place.ParentPlaceId });
                }

            case CreateFactOperation create:
                {
                    Guid? placeId = create.Place is { } placeReference ? await ResolveAsync<Place>(placeReference, state, ct) : null;
                    Fact fact = new()
                    {
                        TreeId = state.TreeId,
                        CreatedAt = now,
                        Type = create.Type,
                        Value = create.Value,
                        DateAsWritten = create.DateAsWritten,
                        PlaceAsWritten = create.PlaceAsWritten,
                        PlaceId = placeId,
                        Order = create.Order,
                    };
                    SetDate(fact, create.Date);
                    db.Facts.Add(fact);
                    return Created(FactRecordType, fact.Id, FactValues(fact));
                }

            case UpdateFactOperation update:
                {
                    Fact fact = await LoadAsync<Fact>(update.Fact, state, ct);
                    if (fact.Type == Vocabulary.MaritalStatus)
                    {
                        CheckMember(update.Value ?? string.Empty, Vocabulary.MaritalStatuses, "invalid_value", "The marital status");
                    }

                    Guid? placeId = update.Place is { } placeReference ? await ResolveAsync<Place>(placeReference, state, ct) : null;
                    object before = FactValues(fact);
                    fact.Value = update.Value;
                    fact.DateAsWritten = update.DateAsWritten;
                    fact.PlaceAsWritten = update.PlaceAsWritten;
                    fact.PlaceId = placeId;
                    SetDate(fact, update.Date);
                    return Updated(FactRecordType, fact, before, FactValues(fact));
                }

            case CreateFactParticipantOperation create:
                {
                    Guid factId = await ResolveAsync<Fact>(create.Fact, state, ct);
                    Guid personId = await ResolveAsync<Person>(create.Person, state, ct);
                    FactParticipant participant = new()
                    {
                        TreeId = state.TreeId,
                        CreatedAt = now,
                        FactId = factId,
                        PersonId = personId,
                        Role = create.Role,
                        RoleAsWritten = create.RoleAsWritten,
                        IsPrincipal = create.IsPrincipal,
                    };
                    db.FactParticipants.Add(participant);
                    return Created(
                        FactParticipantRecordType,
                        participant.Id,
                        new { factId, personId, role = participant.Role, roleAsWritten = participant.RoleAsWritten, isPrincipal = participant.IsPrincipal });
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
                        TreeId = state.TreeId,
                        CreatedAt = now,
                        Kind = create.Kind,
                        FromPersonId = fromPersonId,
                        ToPersonId = toPersonId,
                        RelationshipType = create.RelationshipType,
                        Status = create.Status,
                        Order = create.Order,
                    };
                    db.Relationships.Add(relationship);
                    return Created(RelationshipRecordType, relationship.Id, RelationshipValues(relationship));
                }

            case UpdateRelationshipOperation update:
                {
                    Relationship relationship = await LoadAsync<Relationship>(update.Relationship, state, ct);
                    CheckRelationshipValues(relationship.Kind, update.RelationshipType, update.Status);
                    object before = RelationshipValues(relationship);
                    relationship.RelationshipType = update.RelationshipType;
                    relationship.Status = update.Status;
                    return Updated(RelationshipRecordType, relationship, before, RelationshipValues(relationship));
                }

            default:
                return await ApplyLinkAsync(operation, state, ct);
        }
    }
}