using Kapwa.Core.Model;

namespace Kapwa.Core.Batches;

public partial class BatchExecutor
{
    private const string PersonRecordType = "person";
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
                CheckText(name.NameAsWritten, TextLimits.Short);
                if (string.IsNullOrWhiteSpace(name.NameAsWritten))
                {
                    throw new BatchRejectedException("invalid_text", "A person needs a name as written.");
                }

                CheckNotNegative(name.Order, "The order");
                break;
            case CreateFactOperation fact:
                CheckMember(fact.Type, Vocabulary.FactTypes, "unknown_type", "The fact type");
                CheckText(fact.Value, TextLimits.Long);
                CheckText(fact.DateAsWritten, TextLimits.Short);
                CheckText(fact.PlaceAsWritten, TextLimits.Short);
                break;
            case CreateFactParticipantOperation participant:
                CheckMember(participant.Role, Vocabulary.Roles, "unknown_role", "The role");
                CheckText(participant.RoleAsWritten, TextLimits.Short);
                break;
            case CreateRelationshipOperation relationship:
                CheckMember(relationship.Kind, Vocabulary.RelationshipKinds, "invalid_value", "The relationship kind");
                CheckMember(relationship.RelationshipType, Vocabulary.RelationshipTypes, "invalid_value", "The relationship type");
                CheckMember(relationship.Status, Vocabulary.RelationshipStatuses, "invalid_value", "The relationship status");
                break;
        }
    }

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
                    db.PersonNames.Add(name);
                    return Created(PersonNameRecordType, name.Id, new { personId, nameAsWritten = name.NameAsWritten, order = name.Order });
                }

            case CreateFactOperation create:
                {
                    Fact fact = new()
                    {
                        TreeId = state.TreeId,
                        CreatedAt = now,
                        Type = create.Type,
                        Value = create.Value,
                        DateAsWritten = create.DateAsWritten,
                        PlaceAsWritten = create.PlaceAsWritten,
                    };
                    db.Facts.Add(fact);
                    return Created(FactRecordType, fact.Id, new { type = fact.Type, value = fact.Value, dateAsWritten = fact.DateAsWritten, placeAsWritten = fact.PlaceAsWritten });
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
                    };
                    db.Relationships.Add(relationship);
                    return Created(
                        RelationshipRecordType,
                        relationship.Id,
                        new { kind = relationship.Kind, fromPersonId, toPersonId, relationshipType = relationship.RelationshipType, status = relationship.Status });
                }

            default:
                return await ApplyLinkAsync(operation, state, ct);
        }
    }
}