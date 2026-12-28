import { CitationLocatorView, DateView, RelatedPersonView, RelationshipView, SearchHit } from '../core/models';
import { personView, relationshipView } from '../testing/person';
import { personHit } from '../testing/person-picker';
import { chipName, chipParts, hitDetails, identityLine, longLocator } from './person-lines';

function date(normalized: string): DateView {
  return { normalized, sortDate: normalized, qualifier: 'exact', calendar: 'gregorian' };
}

function locator(where: string | null): CitationLocatorView {
  return {
    untrusted: { locator: where },
    repositories: [],
  };
}

const hit = (known: Partial<SearchHit>): SearchHit => personHit('p1', 'Clara Whitfield', known);

function parent(name: string): RelatedPersonView {
  return { personId: name, sex: null, untrusted: { nameAsWritten: name } };
}

describe('person lines', () => {
  it('names the father and mother, leaving out disproven and step parents, and nothing when neither is known', () => {
    const tie = (id: string, name: string, sex: string, known: Partial<RelationshipView> = {}) => ({
      ...relationshipView(id, { personId: id, sex, untrusted: { nameAsWritten: name }, life: null }),
      ...known,
    });
    const line = (relationships: RelationshipView[]) => identityLine(personView('p1', 'Antonio Alagon', { sex: 'male', relationships }));
    const child = tie('c1', 'Eleuterio Alagon', 'male', { role: 'parent' });

    expect(
      line([
        tie('p3', 'Rosa Cruz', 'female', { status: 'disproven' }),
        tie('p4', 'Pedro Alagon', 'male', { relationshipType: 'step' }),
        tie('p6', 'Tomasa Molina', 'female'),
        tie('p5', 'Agustin Alagon', 'male'),
        child,
      ]),
    ).toBe('Son of Agustin Alagon and Tomasa Molina');
    expect(line([child])).toBeNull();
  });

  it('says what a search hit is known by', () => {
    const born = date('1874-05-02');
    const died = date('1930-01-09');
    const baptism = date('1893-06-01');
    const burial = date('1931-02-03');
    expect(hitDetails(hit({ life: { birth: born, death: died } }))).toBe('1874 – 1930');
    expect(hitDetails(hit({ life: { birth: null, death: died } }))).toBe('died 1930');
    expect(hitDetails(hit({ baptism }))).toBe('baptised 1893');
    expect(hitDetails(hit({ burial }))).toBe('buried 1931');
    expect(hitDetails(hit({ life: { birth: null, death: died }, baptism }))).toBe('baptised 1893 – died 1930');
    expect(hitDetails(hit({ life: { birth: born, death: null }, burial }))).toBe('born 1874 – buried 1931');
    expect(hitDetails(hit({ parents: [parent('Amina Diallo')] }))).toBe('child of Amina Diallo');
    expect(hitDetails(hit({ parents: [parent('Daniel Whitfield'), parent('Amina Diallo'), parent('Rosa Molina')] }))).toBe(
      'child of Daniel Whitfield, Amina Diallo and Rosa Molina',
    );
    expect(hitDetails(hit({ lifeStatus: { status: 'unknown', reason: 'no_dates', year: null }, parents: [] }))).toBe('No dates or parents recorded');
    expect(hitDetails(hit({ parents: [] }))).toBeNull();
  });

  it('splits a chip into its year, its source title and the place in the source, each left out when missing', () => {
    const recorded = date('1917-03-02');
    const place = locator('f. 84, no. 461');
    expect(chipParts(recorded, 'Libro b', place)).toEqual({ year: '1917', title: 'Libro b', where: 'f. 84, no. 461' });
    expect(longLocator(place)).toBe('f. 84, no. 461');
    expect(chipParts(null, 'Libro b', place)).toEqual({ year: null, title: 'Libro b', where: 'f. 84, no. 461' });
    expect(chipParts(recorded, null, place)).toEqual({ year: '1917', title: null, where: 'f. 84, no. 461' });
    expect(chipParts(recorded, 'Libro b', locator(null))).toEqual({ year: '1917', title: 'Libro b', where: null });
    expect(chipParts(recorded, '  ', locator(' '))).toEqual({ year: '1917', title: null, where: 'citation' });
    expect(chipParts(null, null, null)).toEqual({ year: null, title: null, where: 'citation' });
    expect(longLocator(locator(null))).toBe('');
  });

  it('names a chip by the words it shows, then the record date in words', () => {
    const place = locator('f. 153, no. 85');
    expect(chipName(date('1914-11-17'), 'Libro m', place)).toBe('1914 · Libro m · f. 153, no. 85, 17 November 1914');
    expect(chipName(date('1914-11-17'), null, null)).toBe('1914 · citation, 17 November 1914');
    expect(chipName(null, 'Libro m', null)).toBe('Libro m');
    expect(chipName(null, null, null)).toBe('citation');
  });
});
