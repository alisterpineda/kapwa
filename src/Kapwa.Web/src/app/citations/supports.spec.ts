import { CitationView, CitedView } from '../core/models';
import { existingPlace } from '../edit/place-choice';
import { CitationForm, FactLine, FamilyLine, NameRow, emptyFact, emptyFamily, emptyName, formFromCitation } from './citation-form';
import { SupportLine, supportsOf } from './supports';

const people: Record<string, string> = {
  mabel: 'Mabel Aldren',
  walter: 'Walter Venthorpe',
  rosa: 'Rosa Cruz',
  juan: 'Juan Cruz',
};

const persons = (...ids: string[]) => ids.map((id) => ({ personId: id, sex: null, untrusted: { nameAsWritten: people[id] } }));

function citeFact(
  citationLinkId: string,
  type: string,
  ids: string[],
  patch: { roles?: string[]; date?: string; place?: string; value?: string; militaryForce?: string; unit?: string; rank?: string; citedByCount?: number } = {},
): CitedView {
  return {
    citationLinkId,
    position: Number(citationLinkId.slice(1)),
    targetType: 'fact',
    targetId: `f-${citationLinkId}`,
    factOrRelationshipType: type,
    targetDeleted: false,
    persons: persons(...ids),
    citedByCount: patch.citedByCount ?? 1,
    fact: {
      untrusted: { value: patch.value ?? null, militaryForce: patch.militaryForce ?? null, unit: patch.unit ?? null, rank: patch.rank ?? null },
      participants: ids.map((personId, i) => ({ personId, role: patch.roles?.[i] ?? 'subject', untrusted: { roleAsWritten: null, nameAsWritten: null } })),
      date: patch.date ? { normalized: patch.date, qualifier: 'exact', sortDate: patch.date, sortDateEnd: null } : null,
      place: patch.place ? { id: 'pl1', untrusted: { name: patch.place } } : null,
    },
  } as unknown as CitedView;
}

function citeRelationship(citationLinkId: string, parent: string, child: string, relationshipType: string, status: string | null): CitedView {
  return {
    citationLinkId,
    position: Number(citationLinkId.slice(1)),
    targetType: 'relationship',
    targetId: `r-${citationLinkId}`,
    factOrRelationshipType: relationshipType,
    targetDeleted: false,
    persons: persons(parent, child),
    citedByCount: 1,
    relationship: { relationshipType, status, untrusted: { notes: null } },
  };
}

/** A citation with a row for each of the wife, the husband and the child, the wife written under her married name. */
function form(cites: CitedView[]): CitationForm {
  const rows = [
    ['mabel', 'Mabel Venthorpe'],
    ['walter', 'Walter Venthorpe'],
    ['rosa', 'Rosa Cruz'],
  ];
  return formFromCitation({
    id: 'c1',
    version: 1,
    source: { id: 's1', untrusted: { title: 'Register' } },
    untrusted: { locator: null, notes: null },
    repositories: [],
    media: [],
    names: rows.map(([id, written], position) => ({
      id: `name-${id}`,
      position,
      untrusted: { nameAsWritten: written, notes: null },
      person: { personId: id, sex: null, untrusted: { nameAsWritten: people[id] } },
    })),
    cites,
  } as unknown as CitationView);
}

const texts = (lines: SupportLine[] | undefined) => (lines ?? []).map((line) => line.text);

describe('what a citation supports, row by row', () => {
  it('puts each fact and relationship on the rows of the people it is about', () => {
    const stored = form([
      citeFact('l1', 'marriage', ['mabel', 'walter'], { roles: ['spouse', 'spouse'], date: '1910-04-09', place: 'Ashmere' }),
      citeRelationship('l2', 'walter', 'rosa', 'adopted', 'challenged'),
      citeFact('l3', 'birth', ['rosa'], { roles: ['child'], date: 'abt 1915', citedByCount: 3 }),
      citeFact('l4', 'baptism', ['rosa', 'walter'], { roles: ['child', 'parent'] }),
      citeFact('l5', 'residence', ['juan'], { place: 'Ashmere' }),
      citeRelationship('l6', 'juan', 'juan', 'birth', null),
      { citationLinkId: 'l7', position: 7, targetType: 'fact', targetId: 'f-gone', factOrRelationshipType: null, targetDeleted: true, persons: [] },
      citeFact('l8', 'occupation', ['walter'], { value: 'Wheelwright' }),
    ]);
    const [wife, husband, child] = stored.names.map((row) => row.key);
    // A second row linked to the child, an empty one before it, and one that was since unlinked.
    const again: NameRow = { ...emptyName(10), nameAsWritten: 'Rosita', link: 'person', personId: 'rosa', personName: 'Rosa Cruz' };
    const unlinked: NameRow = { ...emptyName(11), nameAsWritten: 'Pedro' };
    const written: FactLine[] = [
      { ...emptyFact(20, 'marriage'), people: [wife, -1], date: '1911' },
      { ...emptyFact(21, 'marriage'), people: [wife, husband] },
      { ...emptyFact(22, 'residence'), people: [unlinked.key], date: '1912' },
      { ...emptyFact(23, 'residence'), people: [husband, child], place: existingPlace('pl2', 'Maribojoc') },
    ];
    const families: FamilyLine[] = [
      { ...emptyFamily(30), child, parents: [wife, husband] },
      { ...emptyFamily(31), child: -1, parents: [husband, -1], type: 'adopted' },
      emptyFamily(32),
    ];

    const found = supportsOf({ ...stored, names: [...stored.names, again, unlinked], facts: [...stored.facts, ...written], families });

    expect(texts(found.rows.get(wife))).toEqual([
      'Marriage with Walter Venthorpe, 9 April 1910, Ashmere',
      'Marriage',
      'Marriage with Walter Venthorpe',
    ]);
    expect(texts(found.rows.get(husband))).toEqual([
      'Marriage with Mabel Aldren, 9 April 1910, Ashmere',
      'Baptism of Rosa Cruz',
      'Occupation, Wheelwright',
      'Marriage with Mabel Aldren',
      'Residence, Maribojoc',
      'Relationship',
    ]);
    expect(texts(found.rows.get(child))).toEqual([
      'Birth, about 1915',
      'Baptism',
      'Child of Walter Venthorpe (adopted), challenged',
      'Residence, Maribojoc',
      'Child of Mabel Aldren and Walter Venthorpe',
    ]);
    expect(texts(found.rows.get(again.key))).toEqual([]);
    expect(texts(found.others)).toEqual([
      'Residence of Juan Cruz, Ashmere',
      'A deleted fact',
      'Juan Cruz, child of Juan Cruz',
      'Residence',
      'Relationship',
    ]);

    expect(found.rows.get(wife)![0]).toEqual({
      kind: 'fact',
      state: 'stored',
      text: 'Marriage with Walter Venthorpe, 9 April 1910, Ashmere',
      citationLinkId: 'l1',
      targetId: 'f-l1',
      personId: 'mabel',
      lineKey: -1,
      otherCitations: 0,
      anchor: true,
      unlinked: false,
      onlyHere: true,
    });
    expect(found.rows.get(husband)![0]).toMatchObject({ personId: 'walter', anchor: false });
    expect(found.rows.get(child)![0]).toMatchObject({ citationLinkId: 'l3', otherCitations: 2, anchor: true });
    expect(found.rows.get(child)![2]).toMatchObject({ kind: 'relationship', state: 'stored', targetId: 'r-l2', personId: 'rosa', lineKey: null, anchor: true });
    expect(found.rows.get(child)![3]).toMatchObject({ state: 'new', citationLinkId: null, targetId: null, personId: null, lineKey: 23, otherCitations: 0, anchor: false });
    expect(found.others[0]).toMatchObject({ personId: 'juan', anchor: true });
    expect(found.others[1]).toMatchObject({ kind: 'fact', state: 'deleted', citationLinkId: 'l7', personId: null, anchor: true });
  });

  it('words a stored military service by its rank, unit and force', () => {
    const stored = form([
      citeFact('l1', 'military_service', ['walter'], {
        militaryForce: 'Luzon Guerrilla Army Forces',
        unit: 'Squadron 203',
        rank: 'Private',
        date: '1944',
        place: 'Laur',
      }),
    ]);

    const found = supportsOf(stored);

    expect(texts(found.rows.get(stored.names[1].key))).toEqual(['Military service, Private, Squadron 203, Luzon Guerrilla Army Forces, 1944, Laur']);
  });

  it('keeps apart two people of one name, and calls a person with no name an unnamed person', () => {
    const namesake = (personId: string) => ({ personId, sex: null, untrusted: { nameAsWritten: 'Juan Cruz' } });
    const cite = (link: string, type: string, personId: string, name: string | null): CitedView => ({
      ...citeFact(link, type, [personId]),
      persons: [{ ...namesake(personId), untrusted: { nameAsWritten: name } }],
    });
    const base = form([cite('l1', 'birth', 'son', 'Juan Cruz'), cite('l2', 'residence', 'father', 'Juan Cruz'), cite('l3', 'death', 'other', null)]);
    const row = (key: number, personId: string): NameRow => ({ ...emptyName(key), nameAsWritten: 'Juan Cruz', link: 'person', personId, personName: 'Juan Cruz' });

    const found = supportsOf({ ...base, names: [row(0, 'son'), row(1, 'father')] });

    expect(texts(found.rows.get(0))).toEqual(['Birth']);
    expect(texts(found.rows.get(1))).toEqual(['Residence']);
    expect(texts(found.others)).toEqual(['Death of Unnamed person']);
  });

  it('names people on a fact linked here or written for a new person, and keeps a tie on the parent when the child has no row', () => {
    const stored = form([
      citeRelationship('l1', 'walter', 'juan', 'birth', null),
      citeFact('l2', 'marriage', ['juan', 'rosa'], { date: '1930' }),
      citeFact('l3', 'baptism', ['juan', 'walter'], { roles: ['parent', 'parent'] }),
      { citationLinkId: 'l4', position: 4, targetType: 'relationship', targetId: 'r-gone', factOrRelationshipType: null, targetDeleted: true, persons: [] },
      citeFact('l5', 'baptism', ['juan'], { roles: ['parent'] }),
    ]);
    const [wife, husband, child] = stored.names.map((row) => row.key);
    const newPerson: NameRow = { ...emptyName(10), nameAsWritten: ' Pedro Aldren ', link: 'new' };
    const linked: FactLine = {
      ...emptyFact(20, 'residence'),
      existingFactId: 'f9',
      people: [wife],
      date: '1920',
      citedPersons: [{ personId: 'mabel', name: 'Mabel Aldren', role: 'subject' }],
    };
    const pair: FactLine = { ...emptyFact(21, 'marriage'), people: [newPerson.key, wife] };

    const found = supportsOf({ ...stored, names: [...stored.names, newPerson], facts: [...stored.facts, linked, pair] });

    expect(texts(found.rows.get(husband))).toEqual(['Baptism of a child', 'Parent of Juan Cruz']);
    expect(texts(found.rows.get(child))).toEqual(['Marriage with Juan Cruz, 1930']);
    expect(texts(found.rows.get(wife))).toEqual(['Residence, 1920', 'Marriage with Pedro Aldren']);
    expect(texts(found.rows.get(newPerson.key))).toEqual(['Marriage with Mabel Aldren']);
    expect(found.rows.get(wife)![0]).toMatchObject({ state: 'linked', targetId: 'f9', personId: 'mabel', citationLinkId: null });
    expect(texts(found.others)).toEqual(['A deleted relationship', 'Baptism of Juan Cruz']);
    expect(found.others[0]).toMatchObject({ kind: 'relationship', state: 'deleted' });
  });
});
