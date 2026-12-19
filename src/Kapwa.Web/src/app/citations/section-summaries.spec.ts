import { CitationForm, NameRow, StoredRelationship, emptyFact, emptyFamily, emptyForm, emptyName, emptyRepositoryRow } from './citation-form';
import { factsSummary, nameCounts, relationshipsSummary, sectionOf, sectionsWith, whereSummary } from './section-summaries';

function name(key: number, nameAsWritten: string, link: NameRow['link'], removed = false): NameRow {
  return { ...emptyName(key), nameAsWritten, link, personId: link === 'person' ? `p${key}` : null, removed };
}

function withLocator(locator: Partial<CitationForm['locator']>, title = ''): CitationForm {
  const form = emptyForm();
  return { ...form, source: { ...form.source, title }, locator: { ...form.locator, ...locator } };
}

describe('section summaries', () => {
  it('counts the names a citation writes and those not linked to anyone', () => {
    const rows = [
      name(0, 'Eleuterio', 'person'),
      name(1, 'Vicente', 'none'),
      name(2, 'Pedro', 'none', true),
      name(3, 'Ana', 'new'),
      emptyName(4),
    ];
    expect(nameCounts(rows)).toEqual({ names: '3 names', unlinked: 1 });
    expect(nameCounts([name(0, 'Eleuterio', 'person'), name(1, 'Ana', 'new'), emptyName(2)])).toEqual({ names: '2 names', unlinked: 0 });
    expect(nameCounts([name(0, 'Eleuterio', 'person'), emptyName(1)]).names).toBe('1 name');
    const notesOnly = { ...emptyName(1), notes: 'padrino' };
    const clearedStored = { ...name(2, '  ', 'none'), id: 'n2' };
    expect(nameCounts([name(0, 'Antonio', 'none'), notesOnly, clearedStored, emptyName(3)])).toEqual({ names: '1 name', unlinked: 1 });
  });

  it('puts where a citation is in one line, the source first only when asked', () => {
    const rows = [
      { ...emptyRepositoryRow(0), repositoryName: 'FamilySearch', chosen: true },
      { ...emptyRepositoryRow(1), repositoryName: 'Parish B', chosen: true },
      emptyRepositoryRow(2),
    ];
    const form = withLocator({ locator: 'bk. 2, f. 153v, no. 85', date: '1914-11-17', repositories: rows }, 'Maribojoc marriages');
    expect(whereSummary(form, false)).toBe('bk. 2, f. 153v, no. 85 · 17 November 1914 · FamilySearch · Parish B');
    expect(whereSummary(form, true)).toMatch(/^Maribojoc marriages · bk\. 2, f\. 153v, no\. 85 · /);
    expect(whereSummary(withLocator({ date: 'not a date' }), false)).toBe('not a date');
    expect(whereSummary(emptyForm(), false)).toBe('');
  });

  it('counts the facts kept, leaving out removed ones and ones whose fact was deleted', () => {
    const kept = emptyFact(0, 'birth');
    const removed = { ...emptyFact(1, 'birth'), removal: 'asking' as const };
    const deleted = { ...emptyFact(2, 'death'), deleted: 'fact' as const };
    expect(factsSummary([kept, removed, deleted])).toBe('1 fact');
    expect(factsSummary([kept, emptyFact(3, 'burial')])).toBe('2 facts');
    expect(factsSummary([])).toBe('0 facts');
  });

  it('counts stored relationships kept and each parent a new line names', () => {
    const relationship = (removal: StoredRelationship['removal']) => ({ removal }) as StoredRelationship;
    const form: CitationForm = {
      ...emptyForm(),
      storedRelationships: [relationship(null), relationship(null), relationship('asking')],
      families: [{ ...emptyFamily(0), child: 1, parents: [2, -1] }],
    };
    expect(relationshipsSummary(form)).toBe('3 relationships');
    expect(relationshipsSummary({ ...form, storedRelationships: [], families: [] })).toBe('0 relationships');
  });

  it('places each problem in its section', () => {
    expect(sectionOf('source')).toBe('where');
    expect(sectionOf('recordDate')).toBe('where');
    expect(sectionOf('name:3')).toBe('names');
    expect(sectionOf('fact:2:date')).toBe('facts');
    expect(sectionOf('family:1')).toBe('relationships');
    expect([...sectionsWith(['locator', 'fact:1', 'fact:2'])]).toEqual(['where', 'facts']);
  });

  it('files a problem with a text under no section', () => {
    expect([...sectionsWith(['text:en', 'name:0'])]).toEqual(['names']);
    expect(sectionsWith(['text:transcription']).size).toBe(0);
  });
});
