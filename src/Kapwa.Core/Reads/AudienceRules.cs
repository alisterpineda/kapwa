using Kapwa.Core.Settings;

namespace Kapwa.Core.Reads;

// Whether an audience reads a fact whole, without its date, place, value and notes, or not at all.
public enum FactShare { Whole, Stripped, Dropped }

// What one audience may see of living people, which include the recently dead when the recent-deaths number is set. A masked
// audience is any whose level is not visible.
public sealed class AudienceRules
{
    // The people shown as living: the living, those whose status is unknown and, when the recent-deaths number is set, the recently dead.
    private readonly HashSet<Guid> living;
    private readonly Dictionary<Guid, MaskedPersonName> names;

    // The audience's settings; null for an audience that reads everything.
    private readonly AudienceSettings? settings;

    internal AudienceRules(
        Actor actor,
        AudienceSettings? settings,
        HashSet<Guid> living,
        Dictionary<Guid, MaskedPersonName> names)
    {
        Actor = actor;
        this.settings = settings;
        this.living = living;
        this.names = names;
        Masks = settings is not null && settings.Level != AudienceSettings.Visible;
    }

    // For viewers, editors and admins: nothing is loaded and nothing is masked.
    public static AudienceRules FullFor(Actor actor) => new(actor, null, [], []);

    public Actor Actor { get; }

    // Whether living people are masked for this audience at all.
    public bool Masks { get; }

    public bool ShowsSourceFiles => AudienceReads.Of(settings).SourceFiles;

    public bool ShowsMemos => AudienceReads.Of(settings).Memos;

    // The living and recently dead people when the audience masks them, otherwise none.
    public IReadOnlySet<Guid> LivingIds => Masks ? living : [];

    public bool IsMasked(Guid personId) => Masks && living.Contains(personId);

    // What a fact shows, by the shared-fact rule: it belongs to its participants in any role but parent, and all of them
    // masked drops it, some of them strips it.
    public FactShare ShareOf(IEnumerable<(Guid PersonId, string Role)> participants) =>
        ShareOf([.. participants.Where(p => p.Role != Vocabulary.Parent).Select(p => p.PersonId)]);

    // The same rule for a fact given by the people it belongs to.
    public FactShare ShareOf(IReadOnlyList<Guid> own)
    {
        int maskedCount = own.Count(IsMasked);
        return maskedCount == 0 ? FactShare.Whole : maskedCount == own.Count ? FactShare.Dropped : FactShare.Stripped;
    }

    // The masked name of a masked person; null for anyone else.
    public MaskedPersonName? MaskedName(Guid personId) => IsMasked(personId) && names.TryGetValue(personId, out MaskedPersonName? name) ? name : null;

    internal AudienceRules With(Actor actor) => new(actor, settings, living, names);
}
