import { CitationView, CitedConclusionView } from '../core/models';
import {
  FactLine,
  NameRow,
  alreadyCitedFactMessage,
  emptyFact,
  emptyForm,
  emptyName,
  factGroups,
  factKey,
  formFromCitation,
  namesSummary,
  problems,
} from './citation-form';

function name(key: number, nameAsWritten: string, link: NameRow['link'], removed = false): NameRow {
  return { ...emptyName(key), nameAsWritten, link, personId: link === 'person' ? `p${key}` : null, removed };
}

describe('citation form', () => {
  it('counts the names a citation writes and those not linked to anyone', () => {
    const rows = [
      name(0, 'Eleuterio', 'person'),
      name(1, 'Vicente', 'none'),
      name(2, 'Pedro', 'none', true),
      name(3, 'Ana', 'new'),
      emptyName(4),
    ];
    expect(namesSummary(rows)).toBe('3 names · 1 not linked');
    expect(namesSummary([name(0, 'Eleuterio', 'person'), name(1, 'Ana', 'new'), emptyName(2)])).toBe('2 names');
    expect(namesSummary([name(0, 'Eleuterio', 'person'), emptyName(1)])).toBe('1 name');
    const describedOnly = { ...emptyName(1), description: 'padrino' };
    const clearedStored = { ...name(2, '  ', 'none'), id: 'n2' };
    expect(namesSummary([name(0, 'Antonio', 'none'), describedOnly, clearedStored, emptyName(3)])).toBe('1 name · 1 not linked');
  });

  it('groups stored facts by their people, shared facts first, then in the order of the names', () => {
    const rows = ['Antonio Alagon', 'Aleja Ramasola', 'Eleuterio Alagon'].map((personName, i) => ({
      ...name(i, personName, 'person'),
      personName,
    }));
    const ids: Record<string, string> = { 'Antonio Alagon': 'p0', 'Aleja Ramasola': 'p1', 'Eleuterio Alagon': 'p2', 'Geronimo Sofranco': 'p9' };
    const stored = (key: number, type: string, personNames: string[], deleted: FactLine['deleted'] = null): FactLine => ({
      ...emptyFact(key, type),
      citationLinkId: `l${key}`,
      citedPersons: personNames.map((n) => ({ personId: ids[n], name: n })),
      deleted,
    });
    const residenceAleja = stored(1, 'residence', ['Aleja Ramasola']);
    const birth = stored(2, 'birth', ['Eleuterio Alagon']);
    const marriage = stored(3, 'marriage', ['Antonio Alagon', 'Aleja Ramasola']);
    const residenceAntonio = stored(4, 'residence', ['Antonio Alagon']);
    const occupation = stored(5, 'occupation', ['Geronimo Sofranco']);
    const deleted = stored(6, 'birth', [], 'fact');
    const baptism = emptyFact(7, 'baptism');
    const lines = [residenceAleja, birth, marriage, residenceAntonio, occupation, deleted, baptism];

    expect(factGroups(lines, rows)).toEqual([
      { heading: 'Antonio Alagon and Aleja Ramasola', lines: [marriage] },
      { heading: 'Antonio Alagon', lines: [residenceAntonio] },
      { heading: 'Aleja Ramasola', lines: [residenceAleja] },
      { heading: 'Eleuterio Alagon', lines: [birth] },
      { heading: 'Geronimo Sofranco', lines: [occupation] },
      { heading: 'No one yet', lines: [deleted] },
    ]);
  });

  it('keeps apart the facts of two people of one name, and orders them by the rows linked to each', () => {
    const rows = [
      { ...name(0, 'Juan Cruz', 'none'), personId: 'son', link: 'person' as const, personName: 'Juan Cruz' },
      { ...name(1, 'Juan Cruz', 'none'), personId: 'father', link: 'person' as const, personName: 'Juan Cruz' },
    ];
    const stored = (key: number, type: string, personIds: string[], personNames: string[]): FactLine => ({
      ...emptyFact(key, type),
      citationLinkId: `l${key}`,
      citedPersons: personIds.map((personId, i) => ({ personId, name: personNames[i] })),
    });
    const fatherOccupation = stored(1, 'occupation', ['father'], ['Juan Cruz']);
    const sonBirth = stored(2, 'birth', ['son'], ['Juan Cruz']);
    const fatherResidence = stored(3, 'residence', ['father'], ['Juan Cruz']);
    const unnamedA = stored(4, 'death', ['a'], ['Unnamed person']);
    const unnamedB = stored(5, 'death', ['b'], ['Unnamed person']);
    // Two people of one name in a marriage are still two people.
    const marriage = stored(6, 'marriage', ['x', 'y'], ['Maria Santos', 'Maria Santos']);

    expect(factGroups([fatherOccupation, sonBirth, fatherResidence, unnamedA, unnamedB, marriage], rows)).toEqual([
      { heading: 'Maria Santos and Maria Santos', lines: [marriage] },
      { heading: 'Juan Cruz', lines: [sonBirth] },
      { heading: 'Juan Cruz', lines: [fatherOccupation, fatherResidence] },
      { heading: 'Unnamed person', lines: [unnamedA] },
      { heading: 'Unnamed person', lines: [unnamedB] },
    ]);
  });

  it('groups by name the stored facts of a draft kept before facts carried person IDs', () => {
    const rows = [{ ...name(0, 'Aleja Ramasola', 'person'), personName: 'Aleja Ramasola' }];
    const byName = (name: string) => [{ personId: null, name }];
    const residence: FactLine = { ...emptyFact(1, 'residence'), citationLinkId: 'l1', citedPersons: byName('Aleja Ramasola') };
    const death: FactLine = { ...emptyFact(2, 'death'), citationLinkId: 'l2', citedPersons: byName('Aleja Ramasola') };
    const birth: FactLine = { ...emptyFact(3, 'birth'), citationLinkId: 'l3', citedPersons: byName('Pedro') };
    expect(factGroups([birth, residence, death], rows)).toEqual([
      { heading: 'Aleja Ramasola', lines: [residence, death] },
      { heading: 'Pedro', lines: [birth] },
    ]);
  });

  it('heads a stored fact about a person with no name as written as an unnamed person', () => {
    const cite: CitedConclusionView = {
      citationLinkId: 'l1',
      position: 0,
      targetType: 'fact',
      targetId: 'f1',
      conclusionType: 'birth',
      targetDeleted: false,
      persons: [{ personId: 'p1', sex: null, untrusted: { nameAsWritten: null } }],
      fact: { untrusted: { value: null }, participants: [], date: null, place: null },
    };
    const view = {
      id: 'c1',
      version: 1,
      source: { id: 's1', untrusted: { title: 'Baptisms' } },
      folioSide: null,
      accessDate: null,
      untrusted: { book: null, folio: null, entryNumber: null, film: null, imageNumber: null, url: null, notes: null, dateAsWritten: null },
      media: [],
      externalIds: [],
      names: [],
      cites: [cite],
    } as unknown as CitationView;
    const form = formFromCitation(view);
    expect(factGroups(form.facts, form.names).map((group) => group.heading)).toEqual(['Unnamed person']);
  });

  it('refuses a new line that points at a fact another line still cites, and lets it once that line is removed', () => {
    const names = [name(0, 'Antonio Alagon', 'person')];
    const stored: FactLine = { ...emptyFact(0, 'birth'), citationLinkId: 'l1', targetId: 'f1', citedByCount: 1 };
    const fresh: FactLine = { ...emptyFact(1, 'birth'), people: [0], existingFactId: 'f1' };
    const form = { ...emptyForm(), names, facts: [stored, fresh] };
    expect(problems(form)[factKey(fresh)]).toBe(alreadyCitedFactMessage);
    expect(problems(form)[factKey(stored)]).toBeUndefined();

    const removed = { ...form, facts: [{ ...stored, removal: 'asking' as const }, fresh] };
    expect(problems(removed)[factKey(fresh)]).toBeUndefined();
  });
});
