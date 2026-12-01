using Kapwa.Core.Batches;
using Kapwa.Core.Conclusions;
using Kapwa.Core.Reads;

namespace Kapwa.Core.Services;

public class ConclusionService(BatchExecutor executor)
{
    private const string PersonKind = "person";
    private const string FactKind = "fact";
    private const string RelationshipKind = "relationship";
    private const string PlaceKind = "place";
    private const string MainRef = "conclusion";
    private const string NameRef = "name";

    public async Task<CreateConclusionResult> CreateAsync(Actor actor, Guid treeId, NewConclusion conclusion, string? idempotencyKey, CancellationToken ct)
    {
        BatchExecutor.RequireWrite(actor);

        bool shaped = conclusion.Kind switch
        {
            PersonKind => conclusion.Person is not null && conclusion.Fact is null && conclusion.Relationship is null && conclusion.Place is null,
            FactKind => conclusion.Fact is not null && conclusion.Person is null && conclusion.Relationship is null && conclusion.Place is null,
            RelationshipKind => conclusion.Relationship is not null && conclusion.Person is null && conclusion.Fact is null && conclusion.Place is null,
            PlaceKind => conclusion.Place is not null && conclusion.Person is null && conclusion.Fact is null && conclusion.Relationship is null,
            _ => false,
        };
        if (!shaped)
        {
            throw new BatchRejectedException("invalid_conclusion", "The kind must be person, fact, relationship or place, with exactly the matching object set and the others left out.");
        }

        List<BatchOperation> operations = [];
        RecordRef main = new(null, MainRef);
        switch (conclusion.Kind)
        {
            case PersonKind:
                NewPerson person = conclusion.Person!;
                operations.Add(new CreatePersonOperation(MainRef, person.Sex ?? Vocabulary.Unknown, person.LivingStatus ?? Vocabulary.Unknown));
                if (person.NameParts?.Contains(null!) == true)
                {
                    throw new BatchRejectedException("invalid_value", "A name part must not be null.");
                }

                IReadOnlyList<NewNamePart> parts = person.NameParts ?? [];
                operations.Add(new CreatePersonNameOperation(NameRef, main, person.NameAsWritten, 0, parts.Count == 0 ? null : SortKey(parts)));
                for (int index = 0; index < parts.Count; index++)
                {
                    operations.Add(new CreateNamePartOperation(null, new RecordRef(null, NameRef), index, parts[index].Type, parts[index].Value));
                }

                break;
            case FactKind:
                NewFact fact = conclusion.Fact!;
                CheckParticipants(fact);
                operations.Add(new CreateFactOperation(MainRef, fact.Type, fact.Value, fact.DateAsWritten, fact.PlaceAsWritten, fact.Date, fact.PlaceId is { } placeId ? new RecordRef(placeId, null) : null, fact.Order ?? 0));
                foreach (NewFactParticipant participant in fact.Participants)
                {
                    operations.Add(new CreateFactParticipantOperation(
                        null, main, new RecordRef(participant.PersonId, null), participant.Role, participant.RoleAsWritten, participant.Principal));
                }

                break;
            case PlaceKind:
                NewPlace place = conclusion.Place!;
                operations.Add(new CreatePlaceOperation(MainRef, place.Name, place.ParentPlaceId is { } parentId ? new RecordRef(parentId, null) : null));
                break;
            default:
                NewRelationship relationship = conclusion.Relationship!;
                operations.Add(new CreateRelationshipOperation(
                    MainRef,
                    Vocabulary.ParentChild,
                    new RecordRef(relationship.ParentPersonId, null),
                    new RecordRef(relationship.ChildPersonId, null),
                    relationship.RelationshipType ?? Vocabulary.Birth,
                    relationship.Status ?? Vocabulary.Proven,
                    relationship.Order ?? 0));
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

    // The surname parts in the order given, then a comma, then the given and middle parts; null when no part contributes.
    private static string? SortKey(IReadOnlyList<NewNamePart> parts)
    {
        string surnames = string.Join(' ', parts.Where(p => Vocabulary.SurnamePartTypes.Contains(p.Type)).Select(p => p.Value));
        string givens = string.Join(' ', parts.Where(p => Vocabulary.GivenPartTypes.Contains(p.Type)).Select(p => p.Value));
        if (surnames.Length == 0 && givens.Length == 0)
        {
            return null;
        }

        return TextNormalizer.Normalize($"{surnames}, {givens}");
    }

    private static void CheckParticipants(NewFact fact)
    {
        ParticipantRules.RequireList(fact.Participants, "A fact");
        ParticipantRules.RequireOnePrincipal(fact.Participants, p => p.Principal, "A fact");
    }
}