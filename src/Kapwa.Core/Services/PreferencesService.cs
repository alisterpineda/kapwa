using Kapwa.Core.Model;
using Kapwa.Core.Reads;
using Kapwa.Core.Settings;
using Kapwa.Core.Writes;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

// A user's own preferences. Each method answers for the user it is given, so nobody reads or sets another's.
public sealed class PreferencesService(KapwaDbContext db, UserPreferences preferences, IReadProjection projection, ReadAudience audience)
{
    // The person the user says they are: the one stored while live, the person kept when that one was merged, or null.
    public async Task<Guid?> SelfPersonIdAsync(Guid userId, CancellationToken ct) =>
        (await preferences.GetAsync<SelfPreferences>(userId, ct)).PersonId is { } stored ? await ReadQueries.LivePersonAsync(db, stored, ct) : null;

    public async Task<PreferencesView> GetAsync(Actor actor, CancellationToken ct)
    {
        AudienceRules rules = await audience.ForAsync(actor, ct);
        RelatedPersonView? person = null;
        if (await SelfPersonIdAsync(actor.UserId, ct) is Guid personId)
        {
            Guid[] ids = [personId];
            person = ReadQueries.ViewRelated(
                personId,
                await ReadQueries.FirstNamesAsync(db, ids, ct),
                await ReadQueries.SexesAsync(db, ids, ct),
                await ReadQueries.PreferredLifeFactsAsync(db, ids, ct));
        }

        return projection.Project(rules, new PreferencesView(new SelfPreferenceView(person)))!;
    }

    // Stores who the user is, or with null that they have chosen nobody. A merged person's ID chooses the person kept.
    public async Task SetSelfAsync(Actor actor, Guid? personId, CancellationToken ct)
    {
        Guid? person = null;
        if (personId is { } given)
        {
            person = await ReadQueries.LivePersonAsync(db, given, ct)
                ?? throw new WriteRejectedException("record_not_found", "The person does not exist.");
        }

        await preferences.UpdateAsync<SelfPreferences>(actor.UserId, self => self.PersonId = person, ct);
    }
}
