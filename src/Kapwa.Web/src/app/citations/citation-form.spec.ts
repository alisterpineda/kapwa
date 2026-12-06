import { CitationView, CitedConclusionView } from '../core/models';
import { FactLine, NameRow, emptyFact, emptyName, factGroups, formFromCitation, namesSummary } from './citation-form';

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
    const stored = (key: number, type: string, personNames: string[], deleted: FactLine['deleted'] = null): FactLine => ({
      ...emptyFact(key, type),
      citationLinkId: `l${key}`,
      personNames,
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
  it('heads a stored fact about a person with no name as written as an unnamed person', () => {
    const cite: CitedConclusionView = {
      citationLinkId: 'l1',
      position: 0,
      targetType: 'fact',
      targetId: 'f1',
      conclusionType: 'birth',
      targetDeleted: false,
      persons: [{ personId: 'p1', sex: null, untrusted: { nameAsWritten: null } }],
      untrusted: { quote: null, note: null, sourceTitle: null },
      fact: { untrusted: { value: null, dateAsWritten: null, placeAsWritten: null }, participants: [], date: null, place: null },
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
});
