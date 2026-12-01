using Kapwa.Core.Batches;
using Kapwa.Core.Conclusions;
using Kapwa.Core.Reads;

namespace Kapwa.Core.Services;

public class ConclusionService(BatchExecutor executor)
{
    private const string PersonKind = "person";
    private const string FactKind = "fact";
    private const string RelationshipKind = "relationship";
    private const string MainRef = "conclusion";
    private const string NameRef = "name";

    public async Task<CreateConclusionResult> CreateAsync(Actor actor, Guid treeId, NewConclusion conclusion, string? idempotencyKey, CancellationToken ct)
    {
        BatchExecutor.RequireWrite(actor);

        bool shaped = conclusion.Kind switch
        {
            PersonKind => conclusion.Person is not null && conclusion.Fact is null && conclusion.Relationship is null,
            FactKind => conclusion.Fact is not null && conclusion.Person is null && conclusion.Relationship is null,
            RelationshipKind => conclusion.Relationship is not null && conclusion.Person is null && conclusion.Fact is null,
            _ => false,
        };
        if (!shaped)
        {
            throw new BatchRejectedException("invalid_conclusion", "The kind must be person, fact or relationship, with exactly the matching object set and the other two left out.");
        }

        List<BatchOperation> operations = [];
        RecordRef main = new(null, MainRef);
        switch (conclusion.Kind)
        {
            case PersonKind:
                NewPerson person = conclusion.Person!;
                operations.Add(new CreatePersonOperation(MainRef, person.Sex ?? Vocabulary.Unknown, person.LivingStatus ?? Vocabulary.Unknown));
                operations.Add(new CreatePersonNameOperation(NameRef, main, person.NameAsWritten, 0));
                break;
            case FactKind:
                NewFact fact = conclusion.Fact!;
                CheckParticipants(fact);
                operations.Add(new CreateFactOperation(MainRef, fact.Type, fact.Value, fact.DateAsWritten, fact.PlaceAsWritten));
                foreach (NewFactParticipant participant in fact.Participants)
                {
                    operations.Add(new CreateFactParticipantOperation(
                        null, main, new RecordRef(participant.PersonId, null), participant.Role, participant.RoleAsWritten, participant.Principal));
                }

                break;
            default:
                NewRelationship relationship = conclusion.Relationship!;
                operations.Add(new CreateRelationshipOperation(
                    MainRef,
                    Vocabulary.ParentChild,
                    new RecordRef(relationship.ParentPersonId, null),
                    new RecordRef(relationship.ChildPersonId, null),
                    relationship.RelationshipType ?? Vocabulary.Birth,
                    relationship.Status ?? Vocabulary.Proven));
                break;
        }

        BatchResult batch = await executor.ExecuteAsync(actor, new BatchRequest(treeId, operations, idempotencyKey), ct);

        Guid IdOf(string reference) => batch.Results.First(r => r.Ref == reference).RecordId;
        return new CreateConclusionResult(
            batch.BatchId,
            conclusion.Kind,
            IdOf(MainRef),
            conclusion.Kind == PersonKind ? IdOf(NameRef) : null);
    }

    private static void CheckParticipants(NewFact fact)
    {
        ParticipantRules.RequireList(fact.Participants, "A fact");
        ParticipantRules.RequireOnePrincipal(fact.Participants, p => p.Principal, "A fact");
    }
}