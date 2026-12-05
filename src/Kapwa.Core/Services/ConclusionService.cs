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
    private const string CoupleKind = "couple";
    internal const string MainRef = "conclusion";
    internal const string NameRef = "name";

    public async Task<CreateConclusionResult> CreateAsync(Actor actor, NewConclusion conclusion, string? idempotencyKey, CancellationToken ct)
    {
        BatchExecutor.RequireWrite(actor);

        object?[] objects = [conclusion.Person, conclusion.Fact, conclusion.Relationship, conclusion.Place, conclusion.Couple];
        object? matching = conclusion.Kind switch
        {
            PersonKind => conclusion.Person,
            FactKind => conclusion.Fact,
            RelationshipKind => conclusion.Relationship,
            PlaceKind => conclusion.Place,
            CoupleKind => conclusion.Couple,
            _ => null,
        };
        bool shaped = matching is not null && objects.Count(o => o is not null) == 1;
        if (!shaped)
        {
            throw new BatchRejectedException("invalid_conclusion", "The kind must be person, fact, relationship, couple or place, with exactly the matching object set and the others left out.");
        }

        List<BatchOperation> operations = [];
        switch (conclusion.Kind)
        {
            case PersonKind:
                operations.AddRange(PersonOperations(conclusion.Person!));
                break;
            case FactKind:
                NewFact fact = conclusion.Fact!;
                CheckParticipants(fact);
                operations.AddRange(FactOperations(fact, MainRef, fact.Order ?? 0));
                break;
            case PlaceKind:
                NewPlace place = conclusion.Place!;
                operations.Add(new CreatePlaceOperation(MainRef, place.Name, place.ParentPlaceId is { } parentId ? new RecordRef(parentId, null) : null));
                break;
            case CoupleKind:
                NewCouple couple = conclusion.Couple!;
                operations.Add(new CreateRelationshipOperation(
                    MainRef,
                    Vocabulary.Couple,
                    new RecordRef(couple.FirstPersonId, null),
                    new RecordRef(couple.SecondPersonId, null),
                    couple.RelationshipType ?? Vocabulary.DefaultRelationshipType(Vocabulary.Couple),
                    Vocabulary.DefaultRelationshipStatus(Vocabulary.Couple),
                    couple.Order ?? 0));
                break;
            default:
                NewRelationship relationship = conclusion.Relationship!;
                operations.Add(new CreateRelationshipOperation(
                    MainRef,
                    Vocabulary.ParentChild,
                    new RecordRef(relationship.ParentPersonId, null),
                    new RecordRef(relationship.ChildPersonId, null),
                    relationship.RelationshipType ?? Vocabulary.DefaultRelationshipType(Vocabulary.ParentChild),
                    relationship.Status ?? Vocabulary.DefaultRelationshipStatus(Vocabulary.ParentChild),
                    relationship.Order ?? 0,
                    relationship.Notes));
                break;
        }

        BatchResult batch = await executor.ExecuteAsync(actor, new BatchRequest(operations, idempotencyKey), ct);

        Guid IdOf(string reference) => batch.Results.First(r => r.Ref == reference).RecordId;
        return new CreateConclusionResult(
            batch.BatchId,
            conclusion.Kind,
            IdOf(MainRef),
            conclusion.Kind == PersonKind ? IdOf(NameRef) : null);
    }

    // The operations that make a person with its first name and the parts of that name; the person takes the ref given,
    // MainRef unless the caller makes several people in one batch.
    internal List<BatchOperation> PersonOperations(NewPerson person, string personRef = MainRef, string nameRef = NameRef)
    {
        List<BatchOperation> operations =
        [
            new CreatePersonOperation(personRef, person.Sex ?? Vocabulary.Unknown, person.LivingStatus ?? Vocabulary.Unknown),
        ];
        IReadOnlyList<NewNamePart> parts = CheckedParts(person.NameParts);
        operations.Add(new CreatePersonNameOperation(nameRef, new RecordRef(null, personRef), person.NameAsWritten, 0, SortKey(parts)));
        operations.AddRange(PartOperations(parts, new RecordRef(null, nameRef)));
        return operations;
    }

    // The parts a name was given, none when it was given no list; a list holding a null is refused.
    internal static IReadOnlyList<NewNamePart> CheckedParts(IReadOnlyList<NewNamePart>? parts)
    {
        if (parts?.Contains(null!) == true)
        {
            throw new BatchRejectedException("invalid_value", "A name part must not be null.");
        }

        return parts ?? [];
    }

    // The operations that write a name's parts, in the order given.
    internal static IEnumerable<BatchOperation> PartOperations(IReadOnlyList<NewNamePart> parts, RecordRef name) =>
        parts.Select((part, index) => new CreateNamePartOperation(null, name, index, part.Type, part.Value));

    // The surname parts in the order given, then a comma, then the given and middle parts. A name with only one of the
    // two sides is that side alone, with no comma; null when no part contributes.
    internal static string? SortKey(IReadOnlyList<NewNamePart> parts)
    {
        string surnames = string.Join(' ', parts.Where(p => Vocabulary.SurnamePartTypes.Contains(p.Type)).Select(p => p.Value));
        string givens = string.Join(' ', parts.Where(p => Vocabulary.GivenPartTypes.Contains(p.Type)).Select(p => p.Value));
        if (surnames.Length == 0 && givens.Length == 0)
        {
            return null;
        }

        return TextNormalizer.Normalize(surnames.Length == 0 || givens.Length == 0 ? surnames + givens : $"{surnames}, {givens}");
    }

    internal static void CheckParticipants(NewFact fact)
    {
        ParticipantRules.RequireList(fact.Participants, "A fact");
        ParticipantRules.RequireParticipants(fact.Participants, p => p.Role, p => p.PersonId, fact.Type, "A fact");
    }

    // The operations that create a fact under the given reference at the given order, then its participants.
    internal static IEnumerable<BatchOperation> FactOperations(NewFact fact, string factRef, int order)
    {
        yield return new CreateFactOperation(
            factRef, fact.Type, fact.Value, fact.DateAsWritten, fact.PlaceAsWritten, fact.Date,
            fact.PlaceId is { } placeId ? new RecordRef(placeId, null) : null, order, fact.Notes);
        foreach (NewFactParticipant participant in fact.Participants)
        {
            yield return new CreateFactParticipantOperation(
                null, new RecordRef(null, factRef), new RecordRef(participant.PersonId, null), participant.Role, participant.RoleAsWritten);
        }
    }
}