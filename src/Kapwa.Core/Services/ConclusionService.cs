using Kapwa.Core.Conclusions;
using Kapwa.Core.Reads;
using Kapwa.Core.Writes;

namespace Kapwa.Core.Services;

public class ConclusionService(TreeWriter writer, TreeWrites writes)
{
    private const string PersonKind = "person";
    private const string FactKind = "fact";
    private const string RelationshipKind = "relationship";
    private const string PlaceKind = "place";

    public async Task<CreateConclusionResult> CreateAsync(Actor actor, NewConclusion conclusion, CancellationToken ct)
    {
        object?[] objects = [conclusion.Person, conclusion.Fact, conclusion.Relationship, conclusion.Place];
        object? matching = conclusion.Kind switch
        {
            PersonKind => conclusion.Person,
            FactKind => conclusion.Fact,
            RelationshipKind => conclusion.Relationship,
            PlaceKind => conclusion.Place,
            _ => null,
        };
        bool shaped = matching is not null && objects.Count(o => o is not null) == 1;
        if (!shaped)
        {
            throw new WriteRejectedException("invalid_conclusion", "The kind must be person, fact, relationship or place, with exactly the matching object set and the others left out.");
        }

        (Guid? batchId, (Guid mainId, Guid? nameId)) = await writer.RunAsync<(Guid, Guid?)>(
            actor,
            async ct =>
            {
                switch (conclusion.Kind)
                {
                    case PersonKind:
                        (Guid personId, Guid firstNameId) = await AddPersonAsync(conclusion.Person!, ct);
                        return (personId, firstNameId);
                    case FactKind:
                        NewFact fact = conclusion.Fact!;
                        CheckParticipants(fact);
                        return (await AddFactAsync(writes, fact, fact.Order ?? 0, ct), null);
                    case PlaceKind:
                        NewPlace place = conclusion.Place!;
                        return (await PlaceService.AddNewPlaceAsync(writes, place.Name, place.ParentPlaceId, place.AlternativeNames, place.Notes, ct), null);
                    default:
                        NewRelationship relationship = conclusion.Relationship!;
                        Guid relationshipId = await writes.CreateRelationshipAsync(
                            relationship.ParentPersonId,
                            relationship.ChildPersonId,
                            relationship.RelationshipType ?? Vocabulary.DefaultRelationshipType,
                            relationship.Status,
                            relationship.Order ?? 0,
                            relationship.Notes,
                            ct);
                        return (relationshipId, null);
                }
            },
            ct);

        return new CreateConclusionResult(
            batchId ?? throw new InvalidOperationException("The write saved nothing."),
            conclusion.Kind,
            mainId,
            nameId);
    }

    // Writes a person, with their notes, their first name and the parts of that name, and answers the IDs of the person and the name.
    internal async Task<(Guid PersonId, Guid NameId)> AddPersonAsync(NewPerson person, CancellationToken ct)
    {
        string sex = person.Sex ?? Vocabulary.Unknown;
        IReadOnlyList<NewNamePart> parts = CheckedParts(person.NameParts);
        string? sortKey = SortKey(parts);
        Guid personId = await writes.CreatePersonAsync(sex, person.Notes, ct);
        Guid nameId = await writes.CreatePersonNameAsync(personId, person.NameAsWritten, 0, sortKey, ct);
        await AddPartsAsync(writes, parts, nameId, ct);
        return (personId, nameId);
    }

    // The parts a name was given, none when it was given no list; a list holding a null is refused.
    internal static IReadOnlyList<NewNamePart> CheckedParts(IReadOnlyList<NewNamePart>? parts)
    {
        if (parts?.Contains(null!) == true)
        {
            throw new WriteRejectedException("invalid_value", "A name part must not be null.");
        }

        return parts ?? [];
    }

    // Writes a name's parts, in the order given.
    internal static async Task AddPartsAsync(TreeWrites writes, IReadOnlyList<NewNamePart> parts, Guid nameId, CancellationToken ct)
    {
        for (int position = 0; position < parts.Count; position++)
        {
            await writes.CreateNamePartAsync(nameId, position, parts[position].Type, parts[position].Value, ct);
        }
    }

    // The surname parts in the order given, then a comma, then the given and middle parts. A name with only one of the
    // two sides is that side alone, with no comma; null when no part contributes.
    internal static string? SortKey(IReadOnlyList<NewNamePart> parts) => SortKey(parts.Select(p => (p.Type, p.Value)).ToList());

    internal static string? SortKey(IReadOnlyList<(string Type, string Value)> parts)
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

    // Writes a fact at the given order, then its participants, and answers the fact's ID.
    internal static Task<Guid> AddFactAsync(TreeWrites writes, NewFact fact, int order, CancellationToken ct) =>
        AddFactAsync(
            writes, fact.Type, fact.Value, fact.Date, fact.PlaceId, order, fact.Notes,
            fact.Participants.Select(p => (p.PersonId, p.Role, p.RoleAsWritten)), ct);

    // Writes a fact, then one participant for each person given, and answers the fact's ID.
    internal static async Task<Guid> AddFactAsync(
        TreeWrites writes,
        string type,
        string? value,
        string? date,
        Guid? placeId,
        int order,
        string? notes,
        IEnumerable<(Guid PersonId, string Role, string? RoleAsWritten)> participants,
        CancellationToken ct)
    {
        Guid factId = await writes.CreateFactAsync(type, value, date, placeId, order, notes, ct);
        foreach ((Guid personId, string role, string? roleAsWritten) in participants)
        {
            await writes.CreateFactParticipantAsync(factId, personId, role, roleAsWritten, ct);
        }

        return factId;
    }
}
