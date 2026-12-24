using Kapwa.Core.Model;
using Kapwa.Core.Settings;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Reads;

// Turns an actor into the rules for its audience, loading them once per audience for the scope. A read asks before its first
// query on a source, citation or memo, since this also sets whether the context leaves out the private ones, and every memo
// for an audience that reads none.
public sealed class ReadAudience(KapwaDbContext db, InstanceSettings settings, TimeProvider clock)
{
    private readonly Dictionary<Audience, Task<AudienceRules>> loaded = [];

    public async Task<AudienceRules> ForAsync(Actor actor, CancellationToken ct)
    {
        // Set on every call, since the rules below are cached and the flags are the context's.
        db.HidesPrivate = actor.Audience != Audience.Full;
        db.HidesMemos = false;
        if (actor.Audience == Audience.Full)
        {
            return AudienceRules.FullFor(actor);
        }

        if (!loaded.TryGetValue(actor.Audience, out Task<AudienceRules>? rules))
        {
            rules = LoadAsync(actor, ct);
            loaded[actor.Audience] = rules;
        }

        AudienceRules result = await rules;
        db.HidesMemos = !result.ShowsMemos;
        return result.Actor == actor ? result : result.With(actor);
    }

    // The people shown as living, as of today, to an audience that does not see them in full.
    public IQueryable<Guid> ShownAsLivingIds(AccessSettings access) => ShownAsLivingIds(access, access.InfersDeaths);

    // How many people are shown as living only while the settings do not infer deaths.
    public async Task<int> CountInferredDeathsAsync(AccessSettings access, CancellationToken ct)
    {
        IQueryable<Guid> inferring = ShownAsLivingIds(access, infersDeaths: true);
        return await ShownAsLivingIds(access, infersDeaths: false).CountAsync(id => !inferring.Contains(id), ct);
    }

    private IQueryable<Guid> ShownAsLivingIds(AccessSettings access, bool infersDeaths)
    {
        DateOnly today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        DateOnly? recentDeathCutoff = access.RecentDeathYears is { } years ? today.AddYears(-years) : null;
        return ReadQueries.ShownAsLivingIds(db, LifeStatus.Cutoff(today), recentDeathCutoff, infersDeaths);
    }

    private async Task<AudienceRules> LoadAsync(Actor actor, CancellationToken ct)
    {
        AccessSettings access = await settings.GetAsync<AccessSettings>(ct);
        AudienceSettings audience = access.For(actor.Audience)!;
        if (audience.Level == AudienceSettings.Visible)
        {
            return new AudienceRules(actor, audience, [], []);
        }

        IQueryable<Guid> livingQuery = ShownAsLivingIds(access);
        HashSet<Guid> living = (await livingQuery.ToListAsync(ct)).ToHashSet();
        Dictionary<Guid, MaskedPersonName> names = await MaskedNamesAsync(livingQuery, living, ct);

        return new AudienceRules(actor, audience, living, names);
    }

    // The masked name of each living person, from their preferred name: the first by order, then ID.
    private async Task<Dictionary<Guid, MaskedPersonName>> MaskedNamesAsync(
        IQueryable<Guid> livingQuery, HashSet<Guid> living, CancellationToken ct)
    {
        List<PersonName> allNames = await db.PersonNames.AsNoTracking()
            .Where(n => livingQuery.Contains(n.PersonId))
            .OrderBy(n => n.Order).ThenBy(n => n.Id)
            .ToListAsync(ct);
        Dictionary<Guid, PersonName> preferred = allNames.GroupBy(n => n.PersonId).ToDictionary(g => g.Key, g => g.First());
        HashSet<Guid> nameIds = preferred.Values.Select(n => n.Id).ToHashSet();
        List<NamePart> partRows = await db.NameParts.AsNoTracking()
            .Where(p => db.PersonNames.Any(n => n.Id == p.PersonNameId && livingQuery.Contains(n.PersonId)))
            .ToListAsync(ct);
        ILookup<Guid, NamePart> parts = partRows.Where(p => nameIds.Contains(p.PersonNameId)).ToLookup(p => p.PersonNameId);

        Dictionary<Guid, MaskedPersonName> result = [];
        foreach (Guid personId in living)
        {
            PersonName? name = preferred.GetValueOrDefault(personId);
            IReadOnlyList<(string Type, string Value)> nameParts = name is null
                ? []
                : parts[name.Id].OrderBy(p => p.Position).Select(p => (p.Type, p.Value)).ToList();
            result[personId] = MaskedNames.Build(nameParts);
        }

        return result;
    }
}