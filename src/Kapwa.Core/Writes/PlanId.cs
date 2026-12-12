namespace Kapwa.Core.Writes;

// A record a plan's step writes to or about: one already stored, by its ID, or one an earlier step makes, by the key the
// service gave it in the plan's Ids. It is resolved only inside a step, when the earlier steps have run.
internal readonly record struct PlanId(Guid? Id, string? Key)
{
    public Guid Resolve(WritePlan plan) => Id ?? plan.Ids[Key!];
}
