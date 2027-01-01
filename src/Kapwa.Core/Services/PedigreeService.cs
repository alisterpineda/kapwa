using Kapwa.Core.Model;
using Kapwa.Core.Reads;
using Kapwa.Core.Writes;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

public class PedigreeService(KapwaDbContext db, IReadProjection projection, ReadAudience audience, TreePeopleReader people, DrawnParentsReader parents)
{
    // The root counts as the first generation, so four generations make 15 slots.
    public const int DefaultGenerations = 4;
    public const int MaxGenerations = 8;

    private sealed record Slot(long Number, Person Person, FollowedMatch? Through, int MoreParents, bool ParentsBeyond);

    // A parent in a slot, with the match when it is the other person of one whose parent they are.
    private sealed record SlotParent(Person Person, FollowedMatch? Through);

    // The person's ancestors, those they have only through a followed possible match among them.
    public Task<PedigreeView?> GetAsync(Actor actor, Guid personId, int generations, CancellationToken ct) =>
        ReadAsync(actor, personId, generations, followsMatches: true, ct);

    // The person's ancestors by recorded relationships alone.
    public Task<PedigreeView?> RecordedAsync(Actor actor, Guid personId, int generations, CancellationToken ct) =>
        ReadAsync(actor, personId, generations, followsMatches: false, ct);

    private async Task<PedigreeView?> ReadAsync(Actor actor, Guid personId, int generations, bool followsMatches, CancellationToken ct)
    {
        if (generations is < 1 or > MaxGenerations)
        {
            throw new WriteRejectedException("invalid_generations", $"A pedigree reads 1 to {MaxGenerations} generations.");
        }

        Person? root = await db.Persons.AsNoTracking().FirstOrDefaultAsync(p => p.Id == personId, ct);
        AudienceRules rules = await audience.ForAsync(actor, ct);
        if (root is null)
        {
            return null;
        }

        IReadOnlyDictionary<Guid, FollowedMatch> matches = followsMatches
            ? await PossibleMatches.FollowedAsync(db, rules, ct)
            : new Dictionary<Guid, FollowedMatch>();
        List<Slot> slots = [];
        // By recorded relationships alone, since siblings never follow a match.
        Dictionary<Guid, DrawnParents> drawnOf = [];
        List<(long Number, SlotParent Parent)> generation = [(1, new SlotParent(root, null))];
        for (int round = 1; round <= generations && generation.Count > 0; round++)
        {
            Dictionary<Guid, DrawnParents> drawn = await parents.ReadAsync(
                PossibleMatches.WithOthers(matches, [.. generation.Select(g => g.Parent.Person.Id)]), ct);
            List<(long Number, SlotParent Parent)> next = [];
            foreach ((long number, (Person child, FollowedMatch? through)) in generation)
            {
                DrawnParents ofChild = drawn.GetValueOrDefault(child.Id) ?? DrawnParents.None;
                drawnOf[child.Id] = ofChild;
                FollowedMatch? match = matches.GetValueOrDefault(child.Id);
                DrawnParents ofOther = (match is null ? null : drawn.GetValueOrDefault(match.OtherPersonId)) ?? DrawnParents.None;
                SlotParent? father = Fill(ofChild.Father, ofOther.Father, ofChild.Mother);
                SlotParent? mother = Fill(ofChild.Mother, ofOther.Mother, ofChild.Father);
                bool lastRound = round == generations;
                slots.Add(new Slot(number, child, through, ofChild.Related - ofChild.Count, lastRound && (father ?? mother) is not null));
                if (!lastRound)
                {
                    if (father is not null)
                    {
                        next.Add((number * 2, father));
                    }

                    if (mother is not null)
                    {
                        next.Add((number * 2 + 1, mother));
                    }
                }

                // The person's own parent keeps the slot. An empty one takes the parent of whoever they may be, unless that is
                // the person themselves or their own parent in the other slot.
                SlotParent? Fill(Person? own, Person? ofMatch, Person? inOtherSlot) =>
                    own is not null ? new SlotParent(own, null)
                    : ofMatch is null || ofMatch.Id == child.Id || ofMatch.Id == inOtherSlot?.Id ? null
                    : new SlotParent(ofMatch, match);
            }

            generation = next;
        }

        // Counted for the last generation too: its people keep their slot when a later read draws their parents.
        Dictionary<Guid, List<Guid>> siblings = await parents.SiblingsAsync(drawnOf, ct);
        Dictionary<Guid, TreePersonView> summaries = await people.ReadAsync(
            [.. slots.SelectMany(s => new[] { s.Person.Id, s.Through?.OtherPersonId }).OfType<Guid>().Distinct()], ct);
        List<PedigreeSlotView> views = slots
            .OrderBy(s => s.Number)
            .Select(s =>
            {
                TreePersonView person = summaries[s.Person.Id];
                return new PedigreeSlotView(
                    s.Number, person.PersonId, person.Sex, s.MoreParents, person.Untrusted,
                    person.Life, person.BirthPlace, s.ParentsBeyond, person.PhotoKey, siblings[s.Person.Id].Count,
                    s.Through is { } match ? new PossibleMatchPersonView(match.PossibleMatchId, match.OtherPersonId, summaries[match.OtherPersonId].Untrusted) : null);
            })
            .ToList();
        return projection.Project(rules, new PedigreeView(root.Id, views));
    }
}
