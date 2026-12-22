import { CitationForm, emptyForm, emptyRepositoryRow } from './citation-form';
import { sectionOf, sectionsWith, whereSummary } from './section-summaries';

function withLocator(locator: Partial<CitationForm['locator']>, title = ''): CitationForm {
  const form = emptyForm();
  return { ...form, source: { ...form.source, title }, locator: { ...form.locator, ...locator } };
}

describe('section summaries', () => {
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

  it('places each problem in its section', () => {
    expect(sectionOf('source')).toBe('where');
    expect(sectionOf('recordDate')).toBe('where');
    expect(sectionOf('name:3')).toBeNull();
    expect(sectionOf('fact:2:date')).toBeNull();
    expect(sectionOf('family:1')).toBeNull();
    expect([...sectionsWith(['locator', 'fact:1', 'family:2'])]).toEqual(['where']);
  });

  it('files a problem with a name, a relationship or a text under no section', () => {
    expect(sectionsWith(['text:en', 'name:0']).size).toBe(0);
    expect(sectionsWith(['text:transcription']).size).toBe(0);
  });
});
