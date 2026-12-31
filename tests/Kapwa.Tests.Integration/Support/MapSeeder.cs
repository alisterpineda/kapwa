using Kapwa.Core;
using Kapwa.Core.Model;
using Kapwa.Core.Services;
using Kapwa.Core.Writes;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kapwa.Tests.Integration.Support;

// Fills a tree with the places, people and facts that a map draws.
public sealed class MapSeeder(IServiceProvider services, Actor actor, CancellationToken ct)
{
    private readonly TestCreates creates = new(services);

    public async Task<Guid> PlaceAsync(string name, Guid? parent = null, decimal? latitude = null, decimal? longitude = null) =>
        (await creates.PlaceAsync(actor, new NewPlace(name, parent, Latitude: latitude, Longitude: longitude), ct)).PlaceId;

    public Task<Guid> PersonAsync(string name) => TestTrees.AddPersonAsync(services, actor, name, "unknown", ct);

    public Task<Guid> FactAsync(string type, Guid person, string role, Guid? place, string? date = null) =>
        FactAsync(type, [(person, role)], place, date);

    public async Task<Guid> FactAsync(string type, IReadOnlyList<(Guid Person, string Role)> people, Guid? place, string? date = null) =>
        (await creates.FactAsync(actor, new NewFact(type, [.. people.Select(p => new NewFactParticipant(p.Person, p.Role))], Date: date, PlaceId: place), ct)).FactId;

    // Puts the person on the fact as a parent, as facts from before relationships held the parents do. No write makes one.
    public async Task AddParentAsync(Guid fact, Guid person)
    {
        string connectionString = services.GetRequiredService<KapwaDbContext>().Database.GetConnectionString()!;
        await using KapwaDbContext db = new TestDatabase(connectionString).CreateDbContext();
        db.FactParticipants.Add(new FactParticipant { FactId = fact, PersonId = person, Role = Vocabulary.Parent });
        await db.SaveChangesAsync(ct);
    }

    // Cites a record of the date given, in a source of its own, for the fact.
    public Task CiteAsync(Guid fact, string? date, string? sourceDate = null, bool isPrivate = false) =>
        TestWrites.RunAsync(
            services,
            actor,
            async (writes, token) =>
            {
                Guid source = await writes.CreateSourceAsync(new SourceValues("Register", Date: sourceDate), token);
                Guid citation = await writes.CreateCitationAsync(source, new CitationValues(null, null, date, null, isPrivate), token);
                await writes.CreateCitationLinkAsync(citation, 0, fact, null, false, token);
            },
            ct);
}
