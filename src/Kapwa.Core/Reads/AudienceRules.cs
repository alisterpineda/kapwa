using Kapwa.Core.Settings;

namespace Kapwa.Core.Reads;

// What one audience may see of living people, which include the recently dead when the recent-deaths number is set, answered per person; every person rule is false unless the audience is masked or hidden.
public sealed class AudienceRules
{
    // The people shown as living: the living, those whose status is unknown and, when the recent-deaths number is set, the recently dead.
    private readonly HashSet<Guid> living;
    private readonly Dictionary<Guid, MaskedPersonName> names;
    private readonly HashSet<Guid> maskedCitations;

    internal AudienceRules(
        Actor actor,
        AudienceSettings? settings,
        HashSet<Guid> living,
        Dictionary<Guid, MaskedPersonName> names,
        HashSet<Guid> maskedCitations)
    {
        Actor = actor;
        Settings = settings;
        this.living = living;
        this.names = names;
        this.maskedCitations = maskedCitations;
        Masks = settings is { Level: AudienceSettings.Masked or AudienceSettings.Hidden };
    }

    // For editors and admins: nothing is loaded and nothing is masked.
    public static AudienceRules FullFor(Actor actor) => new(actor, null, [], [], []);

    public Actor Actor { get; }

    // The audience's settings; null for an audience that reads everything.
    public AudienceSettings? Settings { get; }

    // Whether living people are masked or hidden for this audience at all.
    public bool Masks { get; }

    public bool ShowsSourceFiles => Settings?.SourceFiles ?? true;

    // The living and recently dead people when the audience masks or hides them, otherwise none.
    public IReadOnlySet<Guid> LivingIds => Masks ? living : [];

    public bool IsMasked(Guid personId) => Masks && Settings!.Level == AudienceSettings.Masked && living.Contains(personId);

    public bool IsHidden(Guid personId) => Masks && Settings!.Level == AudienceSettings.Hidden && living.Contains(personId);

    // Hidden, or masked with Facts off: their facts and life dates are withheld.
    public bool FactsProtected(Guid personId) => IsHidden(personId) || (IsMasked(personId) && !Settings!.Facts);

    // Hidden, or masked with Citations in full off: the citations naming them are masked.
    public bool CitationsProtected(Guid personId) => IsHidden(personId) || (IsMasked(personId) && !Settings!.CitationsInFull);

    // Hidden, or masked with Relationships off: they are left out of other people's relationships and charts.
    public bool Unlinked(Guid personId) => IsHidden(personId) || (IsMasked(personId) && !Settings!.Relationships);

    // Hidden, or masked with Photo off: their photo is withheld.
    public bool PhotoProtected(Guid personId) => IsHidden(personId) || (IsMasked(personId) && !Settings!.Photo);

    // The masked name of a masked person; null for anyone else.
    public MaskedPersonName? MaskedName(Guid personId) => IsMasked(personId) && names.TryGetValue(personId, out MaskedPersonName? name) ? name : null;

    // The name a citation name linked to this person shows in place of the one written: their masked name when their
    // citations are protected, otherwise null. Hidden people's citation names are left out instead.
    public string? MaskedCitationName(Guid personId) => CitationsProtected(personId) ? MaskedName(personId)?.Display : null;

    // Whether a citation names a person whose citations are protected.
    public bool CitationMasked(Guid citationId) => Masks && maskedCitations.Contains(citationId);

    // The citations that name a person whose citations are protected.
    public IReadOnlySet<Guid> MaskedCitationIds => Masks ? maskedCitations : [];

    // The IDs behind each rule, for queries that filter before the rows come back.
    public IEnumerable<Guid> HiddenIds => living.Where(IsHidden);

    public IEnumerable<Guid> MaskedIds => living.Where(IsMasked);

    public IEnumerable<Guid> FactsProtectedIds => living.Where(FactsProtected);

    public IEnumerable<Guid> CitationsProtectedIds => living.Where(CitationsProtected);

    public IEnumerable<Guid> UnlinkedIds => living.Where(Unlinked);

    public IEnumerable<Guid> PhotoProtectedIds => living.Where(PhotoProtected);

    internal AudienceRules With(Actor actor) => new(actor, Settings, living, names, maskedCitations);
}
