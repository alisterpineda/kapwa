using Kapwa.Core.Model;
using Kapwa.Core.Reads;

namespace Kapwa.Core.Services;

// The places of one person's facts as a map draws them. It draws the person as PersonService gives them to the reader, so a
// masked person has no facts here, and a fact shared with one has no place. Any fact that keeps its place is one that
// ReadQueries.LocatedPlaceIdsAsync gives the coordinates for.
public class PersonMapService(KapwaDbContext db, PersonService persons)
{
    // Null when there is no such person, a merged one included.
    public async Task<PersonMapResult?> GetAsync(Actor actor, Guid personId, CancellationToken ct)
    {
        if (await persons.GetAsync(actor, personId, ct) is not { } person)
        {
            return null;
        }

        Dictionary<Guid, List<Place>> placesUpFrom = await ReadQueries.PlaceChainsUpFromAsync(db, person.Facts.Select(f => f.Place?.Id), ct);
        List<PersonMapStop> stops = [];
        int unmapped = 0;
        HashSet<string> onceSeen = [];
        foreach (FactView fact in person.Facts)
        {
            bool isOwn = !fact.Participants.Any(p => p.PersonId == person.Id && p.Role == Vocabulary.Parent);
            // Asked of every fact, since the first account of a birth is the preferred one also when it names no place.
            bool isAlternative = isOwn && Vocabulary.FactTypeDefinitionOf(fact.Type)?.Once == true && !onceSeen.Add(fact.Type);
            if (fact.Place is not { } at || placesUpFrom[at.Id] is not [Place place, .. List<Place> above] chain)
            {
                continue;
            }

            int index = chain.FindIndex(p => p.Latitude is not null);
            if (index < 0 || chain[index] is not { Latitude: { } latitude, Longitude: { } longitude } mapped)
            {
                unmapped++;
                continue;
            }

            DateView? recordDate = fact.Date is null && Vocabulary.FactKindOf(fact.Type) == Vocabulary.State
                ? fact.Citations.Select(c => c.RecordDate).OfType<DateView>().MinBy(d => d.SortDate)
                : null;
            stops.Add(new PersonMapStop(
                fact.Id,
                fact.Type,
                fact.Date,
                recordDate,
                (fact.Date ?? recordDate)?.SortDate,
                place.Id,
                mapped.Id,
                chain.Count - index - 1,
                latitude,
                longitude,
                index > 0,
                isOwn,
                isAlternative,
                new UntrustedPersonMapText(place.Name, above.Count > 0 ? string.Join(", ", above.Select(p => p.Name)) : null, mapped.Name)));
        }

        return new PersonMapResult(person.Id, person.Masked, stops, unmapped, person.Names.FirstOrDefault()?.Untrusted ?? new UntrustedName(null));
    }
}
