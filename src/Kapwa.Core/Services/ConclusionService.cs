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
    internal const string MainRef = "conclusion";
    internal const string NameRef = "name";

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

        WritePlan plan = new();
        Guid? batchId = await writer.RunAsync(
            actor,
            async ct =>
            {
                switch (conclusion.Kind)
                {
                    case PersonKind:
                        AddPerson(plan, conclusion.Person!);
                        break;
                    case FactKind:
                        NewFact fact = conclusion.Fact!;
                        CheckParticipants(fact);
                        AddFact(plan, writes, fact, MainRef, fact.Order ?? 0);
                        break;
                    case PlaceKind:
                        NewPlace place = conclusion.Place!;
                        PlaceService.AddNewPlace(plan, writes, MainRef, place.Name, place.ParentPlaceId, place.AlternativeNames);
                        break;
                    default:
                        NewRelationship relationship = conclusion.Relationship!;
                        plan.Add(async ct => plan.Ids[MainRef] = await writes.CreateRelationshipAsync(
                            relationship.ParentPersonId,
                            relationship.ChildPersonId,
                            relationship.RelationshipType ?? Vocabulary.DefaultRelationshipType,
                            relationship.Status ?? Vocabulary.DefaultRelationshipStatus,
                            relationship.Order ?? 0,
                            relationship.Notes,
                            ct));
                        break;
                }

                await plan.RunAsync(ct);
            },
            ct);

        return new CreateConclusionResult(
            batchId ?? throw new InvalidOperationException("The write saved nothing."),
            conclusion.Kind,
            plan.Ids[MainRef],
            conclusion.Kind == PersonKind ? plan.Ids[NameRef] : null);
    }

    // Adds the steps that make a person with its first name and the parts of that name; the person takes the ref given,
    // MainRef unless the caller makes several people in one write.
    internal void AddPerson(WritePlan plan, NewPerson person, string personRef = MainRef, string nameRef = NameRef)
    {
        string sex = person.Sex ?? Vocabulary.Unknown;
        string livingStatus = person.LivingStatus ?? Vocabulary.Unknown;
        plan.Add(async ct => plan.Ids[personRef] = await writes.CreatePersonAsync(sex, livingStatus, ct));
        IReadOnlyList<NewNamePart> parts = CheckedParts(person.NameParts);
        string? sortKey = SortKey(parts);
        plan.Add(async ct => plan.Ids[nameRef] = await writes.CreatePersonNameAsync(plan.Ids[personRef], person.NameAsWritten, 0, sortKey, ct));
        AddParts(plan, writes, parts, new PlanId(null, nameRef));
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

    // Adds the steps that write a name's parts, in the order given.
    internal static void AddParts(WritePlan plan, TreeWrites writes, IReadOnlyList<NewNamePart> parts, PlanId name)
    {
        for (int index = 0; index < parts.Count; index++)
        {
            int position = index;
            NewNamePart part = parts[index];
            plan.Add(ct => writes.CreateNamePartAsync(name.Resolve(plan), position, part.Type, part.Value, ct));
        }
    }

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

    // Adds the steps that create a fact under the given key at the given order, then its participants.
    internal static void AddFact(WritePlan plan, TreeWrites writes, NewFact fact, string factRef, int order) =>
        AddFact(
            plan, writes, factRef, fact.Type, fact.Value, fact.Date, fact.PlaceId, order, fact.Notes,
            fact.Participants.Select(p => (new PlanId(p.PersonId, null), p.Role, p.RoleAsWritten)));

    // Adds the step that creates a fact under the key given, then one for each of its participants, who may be people the
    // same write creates.
    internal static void AddFact(
        WritePlan plan,
        TreeWrites writes,
        string factRef,
        string type,
        string? value,
        string? date,
        Guid? placeId,
        int order,
        string? notes,
        IEnumerable<(PlanId Person, string Role, string? RoleAsWritten)> participants)
    {
        plan.Add(async ct => plan.Ids[factRef] = await writes.CreateFactAsync(type, value, date, placeId, order, notes, ct));
        foreach ((PlanId person, string role, string? roleAsWritten) in participants)
        {
            plan.Add(ct => writes.CreateFactParticipantAsync(plan.Ids[factRef], person.Resolve(plan), role, roleAsWritten, ct));
        }
    }
}
