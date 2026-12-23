namespace Kapwa.Core.Issues;

// One person recorded as another's parent, by the relationship that says so.
public sealed record ParentTie(Guid RelationshipId, Guid ParentId, Guid ChildId);

// People who are all each other's ancestors, and the relationships among them, both by ID.
public sealed record ParentLoop(IReadOnlyList<Guid> PersonIds, IReadOnlyList<Guid> RelationshipIds);

// Finds who is their own ancestor: each group of two or more people who all reach each other from parent to child, which
// is a strongly connected component. It walks with stacks of its own, since a loop or a line can be as long as the tree.
public static class ParentLoops
{
    public static IReadOnlyList<ParentLoop> Find(IEnumerable<ParentTie> ties)
    {
        ParentTie[] all = [.. ties];
        ILookup<Guid, Guid> childrenOf = all.ToLookup(t => t.ParentId, t => t.ChildId);

        // Tarjan's algorithm. A person's index is when the walk reached them, and their low the earliest index they lead back to
        // among those still open, the people who are in no group yet.
        Dictionary<Guid, int> indexes = [];
        Dictionary<Guid, int> lows = [];
        Dictionary<Guid, int> groupOf = [];
        Stack<Guid> open = [];
        Stack<(Guid Person, IEnumerator<Guid> Children)> walk = [];
        List<List<Guid>> groups = [];

        void Reach(Guid person)
        {
            indexes[person] = lows[person] = indexes.Count;
            open.Push(person);
            walk.Push((person, childrenOf[person].GetEnumerator()));
        }

        foreach (ParentTie tie in all)
        {
            if (indexes.ContainsKey(tie.ParentId))
            {
                continue;
            }

            Reach(tie.ParentId);
            while (walk.TryPeek(out (Guid Person, IEnumerator<Guid> Children) at))
            {
                if (at.Children.MoveNext())
                {
                    Guid child = at.Children.Current;
                    if (!indexes.TryGetValue(child, out int index))
                    {
                        Reach(child);
                    }
                    else if (!groupOf.ContainsKey(child))
                    {
                        lows[at.Person] = Math.Min(lows[at.Person], index);
                    }

                    continue;
                }

                walk.Pop();
                if (walk.TryPeek(out (Guid Person, IEnumerator<Guid> Children) from))
                {
                    lows[from.Person] = Math.Min(lows[from.Person], lows[at.Person]);
                }

                if (lows[at.Person] != indexes[at.Person])
                {
                    continue;
                }

                List<Guid> group = [];
                Guid member;
                do
                {
                    member = open.Pop();
                    groupOf[member] = groups.Count;
                    group.Add(member);
                }
                while (member != at.Person);

                groups.Add(group);
            }
        }

        ILookup<int, Guid> relationshipsOf = all
            .Where(t => groupOf[t.ParentId] == groupOf[t.ChildId])
            .ToLookup(t => groupOf[t.ParentId], t => t.RelationshipId);
        return
        [
            .. groups
                .Select((people, group) => (People: people, Group: group))
                .Where(g => g.People.Count > 1)
                .Select(g => new ParentLoop([.. g.People.Order()], [.. relationshipsOf[g.Group].Order()])),
        ];
    }
}
