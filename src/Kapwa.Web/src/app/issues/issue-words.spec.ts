import { IssueView } from '../core/models';
import { issueView } from '../testing/issue';
import { issueProblem, issueRecord } from './issue-words';

describe('issue words', () => {
  const people = (...names: string[]) => ({ untrusted: { record: null, locator: null, people: names, records: [] } });
  const problem = (overrides: Partial<IssueView>) => issueProblem(issueView('k', overrides));

  it('says what contradicts what in a data issue', () => {
    expect(problem({ kind: 'fact_before_birth', factType: 'death', date: '1890', otherDate: '1892' })).toBe('Death 1890 is before birth 1892');
    expect(problem({ kind: 'fact_after_death', factType: 'residence', date: '1901', otherDate: '1899' })).toBe('Residence 1901 is after death 1899');
    expect(problem({ kind: 'parent_not_older', date: '1890', otherDate: '1885', ...people('Jose Reyes') })).toBe(
      'Parent Jose Reyes, born 1890, is not older than this child, born 1885',
    );
    expect(problem({ kind: 'born_after_parent_death', date: '1905', otherDate: '1899', ...people('Jose Reyes') })).toBe(
      'Born 1905, after the death of Jose Reyes in 1899',
    );
    const bornAfter = (otherDate: string) => problem({ kind: 'born_after_parent_death', date: '1905', otherDate, ...people('Jose Reyes') });
    expect(bornAfter('1899-03')).toBe('Born 1905, after the death of Jose Reyes in March 1899');
    expect(bornAfter('1899-03-05')).toBe('Born 1905, after the death of Jose Reyes on 5 March 1899');
    expect(bornAfter('abt 1880')).toBe('Born 1905, after the death of Jose Reyes about 1880');
    expect(problem({ kind: 'duplicate_relationship', ...people('Jose Reyes') })).toBe('Jose Reyes is recorded as a parent twice');
  });

  it('says what is recorded twice or loops', () => {
    expect(problem({ kind: 'parent_child_loop', ...people('Ana Reyes', 'Ben Cruz') })).toBe('Is their own ancestor, through Ana Reyes and Ben Cruz');
    expect(problem({ kind: 'duplicate_couple_fact', factType: 'marriage', ...people('Ana Reyes') })).toBe('Marriage with Ana Reyes is recorded twice');
    expect(problem({ kind: 'duplicate_couple_fact', factType: 'partnership', ...people('') })).toBe(
      'Partnership with Unnamed person is recorded twice',
    );

    const loadedTwice = (title: string | null, locator: string | null) =>
      problem({
        kind: 'duplicate_citation',
        record: { type: 'citation', id: 'c1' },
        records: [
          { type: 'citation', id: 'c1' },
          { type: 'citation', id: 'c2' },
        ],
        untrusted: { record: 'Register of Loay', locator: 'no. 4', people: [], records: [{ title: 'Register of Loay', locator: 'no. 4' }, { title, locator }] },
      });
    expect(loadedTwice('Baptisms', 'f. 23v')).toBe('Also loaded as Baptisms f. 23v');
    expect(loadedTwice('Baptisms', null)).toBe('Also loaded as Baptisms');
    // Deleted since the check that found it.
    expect(loadedTwice(null, null)).toBe('Also loaded as another citation');

    const shared = (title: string | null) =>
      problem({
        kind: 'shared_external_id',
        detail: 'familysearch',
        records: [
          { type: 'person', id: 'p1' },
          { type: 'person', id: 'p2' },
          { type: 'external_id', id: 'e1' },
          { type: 'external_id', id: 'e2' },
        ],
        untrusted: {
          record: null,
          locator: null,
          people: ['Ana Reyes'],
          records: [
            { title: 'Ben Cruz', locator: null },
            { title: 'Ana Reyes', locator: null },
            { title, locator: null },
            { title, locator: null },
          ],
        },
      });
    expect(shared('LZ6M-QX4')).toBe('Shares the FamilySearch ID LZ6M-QX4 with Ana Reyes');
    // Removed since the check that found it.
    expect(shared(null)).toBe('Shares the FamilySearch ID with Ana Reyes');
  });

  it('names the living people a record leads to', () => {
    expect(problem({ kind: 'citation_about_living', detail: 'names', ...people('Ana Reyes') })).toBe('Names a living person: Ana Reyes');
    expect(problem({ kind: 'citation_about_living', detail: 'backs', ...people('Ana Reyes') })).toBe(
      'Backs a fact or relationship of a living person: Ana Reyes',
    );
    expect(problem({ kind: 'note_about_living', ...people('Ana Reyes') })).toBe('Links to a living person: Ana Reyes');
    expect(problem({ kind: 'photo_original', ...people('Ana Reyes') })).toBe('Holds the original photo of a living person: Ana Reyes');
    expect(problem({ kind: 'citation_about_living', detail: 'names', ...people('Ana Reyes', 'Ben Cruz', '') })).toBe(
      'Names living people: Ana Reyes, Ben Cruz and Unnamed person',
    );
  });

  it('says which text writes a living person’s name, without repeating it', () => {
    const inText = (detail: string, ...names: string[]) => problem({ kind: 'living_name_in_text', detail, ...people(...names) });

    expect(inText('title', 'Ana Reyes')).toBe('Title names a living person');
    expect(inText('notes', 'Ana Reyes')).toBe('Notes name a living person');
    expect(inText('text', 'Ana Reyes')).toBe('Text names a living person');
    expect(inText('file_name', 'Ana Reyes')).toBe('File name names a living person');
    expect(inText('title', 'Ana Reyes', 'Ben Cruz')).toBe('Title names living people');
    expect(inText('notes', 'Ana Reyes', 'Ben Cruz')).toBe('Notes name living people');
  });

  it('calls a record by its kind, its name and where in its source it is', () => {
    const record = (type: IssueView['record']['type'], name: string | null, locator: string | null = null) =>
      issueRecord(issueView('k', { record: { type, id: 'r1' }, untrusted: { record: name, locator, people: [], records: [] } }));

    expect(record('person', null)).toEqual({ text: 'Person · Unnamed person', path: '/persons' });
    expect(record('place', 'Loay')).toEqual({ text: 'Place · Loay', path: '/places' });
    expect(record('source', 'Photo of Ana')).toEqual({ text: 'Source · Photo of Ana', path: '/sources' });
    expect(record('citation', 'Baptisms', 'p4')).toEqual({ text: 'Citation · Baptisms p4', path: '/citations' });
    expect(record('citation', 'Baptisms')).toEqual({ text: 'Citation · Baptisms', path: '/citations' });
    expect(record('repository', 'Archive')).toEqual({ text: 'Repository · Archive', path: '/repositories' });
    expect(record('research_note', 'Where was Ana married?')).toEqual({ text: 'Research note · Where was Ana married?', path: '/research' });
  });
});
