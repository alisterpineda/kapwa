using Kapwa.Core.Model;
using Kapwa.Core.Reads;
using Kapwa.Core.Settings;
using Kapwa.Core.Writes;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

// The preferences of whoever is signed in to the web app. The stored ones are read and set for the user given alone, so nobody
// reads or sets another's.
public sealed class PreferencesService(
    KapwaDbContext db, UserPreferences preferences, IReadProjection projection, ReadAudience audience, SelfSuggestions suggestions)
{
    // The person the user says they are: the one stored while live, the person kept when that one was merged, or null.
    public async Task<Guid?> SelfPersonIdAsync(Guid userId, CancellationToken ct) =>
        await LivePersonIdAsync((await preferences.GetAsync<SelfPreferences>(userId, ct)).PersonId, ct);

    // The person a kept ID stands for now: the one given while live, the person kept when that one was merged, or null.
    public async Task<Guid?> LivePersonIdAsync(Guid? personId, CancellationToken ct) =>
        personId is { } given ? await ReadQueries.LivePersonAsync(db, given, ct) : null;

    // The preferences as the actor may read them, with selfPersonId as the person they say they are.
    public async Task<PreferencesView> GetAsync(Actor actor, Guid? selfPersonId, CancellationToken ct)
    {
        AudienceRules rules = await audience.ForAsync(actor, ct);
        RelatedPersonView? person = null;
        if (selfPersonId is Guid personId)
        {
            Guid[] ids = [personId];
            person = ReadQueries.ViewRelated(
                personId,
                await ReadQueries.FirstNamesAsync(db, ids, ct),
                await ReadQueries.SexesAsync(db, ids, ct),
                await ReadQueries.PreferredLifeFactsAsync(db, ids, ct));
        }

        SelfSuggestionView? suggestion = await suggestions.ForAsync(rules, actor.UserId, ct);

        // Only an account is suggested anyone, so no preferences are read for a shared password's session. A stored person
        // counts as an answer even once deleted.
        bool asksOnHome = suggestion is not null
            && await preferences.GetAsync<SelfPreferences>(actor.UserId, ct) is { HomeCardClosed: false, PersonId: null };
        return projection.Project(rules, new PreferencesView(new SelfPreferenceView(person, suggestion, asksOnHome)))!;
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

        await preferences.UpdateAsync<SelfPreferences>(
            actor.UserId,
            self =>
            {
                self.PersonId = person;
                self.HomeCardClosed = true;
            },
            ct);
    }

    // Stores that the home page need not ask who the user is, whoever they have or have not chosen.
    public Task CloseHomeCardAsync(Actor actor, CancellationToken ct) =>
        preferences.UpdateAsync<SelfPreferences>(actor.UserId, self => self.HomeCardClosed = true, ct);
}
