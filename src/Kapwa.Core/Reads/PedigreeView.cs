namespace Kapwa.Core.Reads;

public sealed record PedigreeView(Guid RootPersonId, IReadOnlyList<PedigreeSlotView> Slots);

public sealed record PedigreeSlotView(
    int Number, Guid PersonId, string Sex, int MoreParents, UntrustedName Untrusted,
    LifeDatesView? Life = null, UntrustedPlaceName? BirthPlace = null, int Conclusions = 0, int Cited = 0);