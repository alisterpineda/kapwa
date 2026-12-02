using Kapwa.Core.Batches;
using Kapwa.Core.Model;

namespace Kapwa.Core.Services;

// Whether a claim's participants, resolved through asserted identity links, still stand for the persons on the conclusion it supports.
// A null person is a participant with no asserted link, which makes either answer false.
public static class SupportConsistency
{
    public static bool FactIsConsistent(
        string claimType,
        IReadOnlyList<(string Role, Guid? PersonId)> resolved,
        string factType,
        IReadOnlyList<(string Role, Guid PersonId)> held) =>
        factType == claimType
        && resolved.All(r => r.PersonId is not null && held.Any(h => h.PersonId == r.PersonId && h.Role == r.Role));

    public static bool RelationshipIsConsistent(
        string claimType,
        IReadOnlyList<(string Role, Guid? PersonId)> resolved,
        string kind,
        Guid fromPersonId,
        Guid toPersonId)
    {
        if (resolved.Any(r => r.PersonId is null))
        {
            return false;
        }

        return claimType switch
        {
            Vocabulary.ParentChild => kind == Vocabulary.ParentChild
                && resolved.Any(r => r.Role == Vocabulary.Parent && r.PersonId == fromPersonId)
                && resolved.Any(r => r.Role == Vocabulary.Child && r.PersonId == toPersonId),
            Vocabulary.Couple => kind == Vocabulary.Couple
                && resolved.Count == 2
                && resolved.All(r => r.Role == Vocabulary.Spouse)
                && resolved.Any(r => r.PersonId == fromPersonId)
                && resolved.Any(r => r.PersonId == toPersonId),
            _ => false,
        };
    }

    // Whether a support link should be looked at again: its claim's participants, among the given ones,
    // no longer resolve through the asserted links to the persons the fact holds.
    public static bool NeedsReview(Claim claim, IEnumerable<ClaimParticipant> participants, IReadOnlyDictionary<Guid, IdentityLink> asserted, Fact fact, IEnumerable<FactParticipant> holders) =>
        !FactIsConsistent(claim.Type, Resolve(claim, participants, asserted), fact.Type, holders.Select(h => (h.Role, h.PersonId)).ToList());

    public static bool NeedsReview(Claim claim, IEnumerable<ClaimParticipant> participants, IReadOnlyDictionary<Guid, IdentityLink> asserted, Relationship relationship) =>
        !RelationshipIsConsistent(claim.Type, Resolve(claim, participants, asserted), relationship.Kind, relationship.FromPersonId, relationship.ToPersonId);

    private static List<(string Role, Guid? PersonId)> Resolve(Claim claim, IEnumerable<ClaimParticipant> participants, IReadOnlyDictionary<Guid, IdentityLink> asserted) =>
        participants
            .Where(p => p.ClaimId == claim.Id)
            .Select(p => (p.Role, asserted.TryGetValue(p.RecordPersonId, out IdentityLink? link) ? (Guid?)link.PersonId : null))
            .ToList();
}