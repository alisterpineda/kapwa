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
            person = (await ReadQueries.RelatedPeopleAsync(db, [personId], ct))[personId];
        }

        SelfSuggestionView? suggestion = await suggestions.ForAsync(rules, actor.UserId, ct);
        return projection.Project(rules, new PreferencesView(new SelfPreferenceView(person, suggestion)))!;
    }

    // Stores who the user is, or with null that they have chosen nobody. A merged person's ID chooses the person kept.
    public async Task SetSelfAsync(Actor actor, Guid? personId, CancellationToken ct)
    {
        Guid? person = await ReadQueries.ChosenPersonAsync(db, personId, ct);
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

    // How the user has arranged the home page, both parts null until they have.
    public Task<HomePreferences> HomeLayoutAsync(Actor actor, CancellationToken ct) =>
        preferences.GetAsync<HomePreferences>(actor.UserId, ct);

    // Stores the whole layout in place of the one before.
    public async Task SetHomeLayoutAsync(Actor actor, HomePreferences layout, CancellationToken ct)
    {
        layout.Check();
        await preferences.UpdateAsync<HomePreferences>(
            actor.UserId,
            home =>
            {
                home.Template = layout.Template;
                home.Widgets = layout.Widgets;
            },
            ct);
    }
}
