import { IssueView } from '../core/models';
import { issueView, namingPeople } from '../testing/issue';
import { issueProblem, issueRecord, issueSentence } from './issue-words';

describe('issue words', () => {
  const people = (...names: string[]) => namingPeople(names);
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

  it('names a possible duplicate from the side of either person', () => {
    const issue = issueView('k', {
      kind: 'possible_duplicate_people',
      record: { type: 'person', id: 'p1' },
      records: [
        { type: 'person', id: 'p1' },
        { type: 'person', id: 'p2' },
      ],
      untrusted: {
        record: 'José Cruz',
        locator: null,
        people: ['Jose Cruz'],
        records: [
          { title: 'José Cruz', locator: null },
          { title: 'Jose Cruz', locator: null },
        ],
      },
    });

    expect(issueSentence(issue, { type: 'person', id: 'p1' })).toEqual([
      { text: 'May be the same person as ' },
      { text: 'Jose Cruz', link: '/persons/p2' },
    ]);
    expect(issueSentence(issue, { type: 'person', id: 'p2' })).toEqual([
      { text: 'May be the same person as ' },
      { text: 'José Cruz', link: '/persons/p1' },
    ]);
    expect(issueProblem(issue)).toBe('May be the same person as Jose Cruz');
  });

  it('words an issue from the side of the record whose page shows it', () => {
    type Page = IssueView['record'];
    const person = (id: string): Page => ({ type: 'person', id });
    const citation = (id: string): Page => ({ type: 'citation', id });

    /** An issue about the first of `records`, each with what it is called. */
    const about = (overrides: Partial<IssueView>, ...records: [IssueView['records'][number], string | null, string?][]) =>
      issueView('k', {
        ...overrides,
        record: records[0][0] as Page,
        records: records.map(([record]) => record),
        untrusted: {
          record: records[0][1],
          locator: records[0][2] ?? null,
          people: [],
          records: records.map(([, title, locator]) => ({ title, locator: locator ?? null })),
        },
      });

    /** The sentence on the page of `here`, and where each of its links leads. */
    const said = (issue: IssueView, here: Page) => {
      const parts = issueSentence(issue, here);
      return [parts.map((part) => part.text).join(''), ...parts.flatMap((part) => (part.link ? [`${part.text} ${part.link}`] : []))];
    };

    const dated = about({ kind: 'fact_before_birth', factType: 'baptism', date: '1890', otherDate: '1892' }, [person('p1'), 'Pedro Reyes']);
    expect(said(dated, person('p1'))).toEqual(['Baptism 1890 is before birth 1892']);
    const after = about({ kind: 'fact_after_death', factType: 'residence', date: '1901', otherDate: '1899' }, [person('p1'), 'Pedro Reyes']);
    expect(said(after, person('p1'))).toEqual(['Residence 1901 is after death 1899']);

    const family: [IssueView['records'][number], string | null][] = [
      [person('child'), 'Rosa Reyes'],
      [person('parent'), 'Jose Reyes'],
      [{ type: 'relationship', id: 'r1' }, null],
    ];
    const older = about({ kind: 'parent_not_older', date: '1890', otherDate: '1885' }, ...family);
    expect(said(older, person('child'))).toEqual([
      'Parent Jose Reyes, born 1890, is not older than this child, born 1885',
      'Jose Reyes /persons/parent',
    ]);
    expect(said(older, person('parent'))).toEqual([
      'Child Rosa Reyes, born 1885, is not younger than this parent, born 1890',
      'Rosa Reyes /persons/child',
    ]);

    const orphan = about({ kind: 'born_after_parent_death', date: '1905', otherDate: '1899' }, ...family);
    expect(said(orphan, person('child'))).toEqual(['Born 1905, after the death of Jose Reyes in 1899', 'Jose Reyes /persons/parent']);
    expect(said(orphan, person('parent'))).toEqual([
      'Child Rosa Reyes was born in 1905, after this parent’s death in 1899',
      'Rosa Reyes /persons/child',
    ]);

    const twice = about({ kind: 'duplicate_relationship' }, ...family);
    expect(said(twice, person('child'))).toEqual(['Jose Reyes is recorded as a parent twice', 'Jose Reyes /persons/parent']);
    expect(said(twice, person('parent'))).toEqual(['Rosa Reyes is recorded as a child twice', 'Rosa Reyes /persons/child']);

    // Others are named in the order of their names, the unnamed first, whatever order the records are in.
    const loop = about(
      { kind: 'parent_child_loop' },
      [person('p1'), 'Ben Cruz'],
      [person('p2'), 'Zoe Reyes'],
      [person('p3'), 'ána reyes'],
      [person('p4'), null],
      [{ type: 'relationship', id: 'r1' }, null],
    );
    expect(said(loop, person('p1'))).toEqual([
      'Is their own ancestor, through Unnamed person, ána reyes and Zoe Reyes',
      'Unnamed person /persons/p4',
      'ána reyes /persons/p3',
      'Zoe Reyes /persons/p2',
    ]);
    expect(said(loop, person('p3'))).toEqual([
      'Is their own ancestor, through Unnamed person, Ben Cruz and Zoe Reyes',
      'Unnamed person /persons/p4',
      'Ben Cruz /persons/p1',
      'Zoe Reyes /persons/p2',
    ]);

    const couple = about({ kind: 'duplicate_couple_fact', factType: 'marriage' }, [person('p1'), 'Ana Reyes'], [person('p2'), 'Ben Cruz']);
    expect(said(couple, person('p1'))).toEqual(['Marriage with Ben Cruz is recorded twice', 'Ben Cruz /persons/p2']);
    expect(said(couple, person('p2'))).toEqual(['Marriage with Ana Reyes is recorded twice', 'Ana Reyes /persons/p1']);

    const loaded = about({ kind: 'duplicate_citation' }, [citation('c1'), 'Register', 'no. 4'], [citation('c2'), 'Baptisms', 'f. 23v']);
    expect(said(loaded, citation('c1'))).toEqual(['Also loaded as Baptisms f. 23v', 'Baptisms f. 23v /citations/c2']);
    expect(said(loaded, citation('c2'))).toEqual(['Also loaded as Register no. 4', 'Register no. 4 /citations/c1']);
    // Deleted since the check that found it, so there is nothing to link.
    const gone = about({ kind: 'duplicate_citation' }, [citation('c1'), 'Register'], [citation('c2'), null]);
    expect(said(gone, citation('c1'))).toEqual(['Also loaded as another citation']);

    const shared = about(
      { kind: 'shared_external_id', detail: 'familysearch' },
      [person('p1'), 'Ben Cruz'],
      [person('p2'), 'Zoe Reyes'],
      [person('p3'), 'Ana Reyes'],
      [{ type: 'external_id', id: 'e1' }, 'LZ6M-QX4'],
    );
    expect(said(shared, person('p1'))).toEqual([
      'Shares the FamilySearch ID LZ6M-QX4 with Ana Reyes and Zoe Reyes',
      'Ana Reyes /persons/p3',
      'Zoe Reyes /persons/p2',
    ]);
    expect(said(shared, person('p2'))).toEqual([
      'Shares the FamilySearch ID LZ6M-QX4 with Ana Reyes and Ben Cruz',
      'Ana Reyes /persons/p3',
      'Ben Cruz /persons/p1',
    ]);

    const privacy = (kind: IssueView['kind'], detail: string | null, record: Page) =>
      about({ kind, detail, category: 'privacy' }, [record, 'Register'], [person('p1'), 'Ana Reyes'], [{ type: 'fact', id: 'f1' }, null]);
    const onCitation = (kind: IssueView['kind'], detail: string | null = null) => said(privacy(kind, detail, citation('c1')), citation('c1'));
    const ana = 'Ana Reyes /persons/p1';
    expect(onCitation('citation_about_living', 'names')).toEqual(['Names a living person: Ana Reyes', ana]);
    expect(onCitation('citation_about_living', 'backs')).toEqual(['Backs a fact or relationship of a living person: Ana Reyes', ana]);
    expect(onCitation('note_about_living')).toEqual(['Links to a living person: Ana Reyes', ana]);
    expect(onCitation('photo_original')).toEqual(['Holds the original photo of a living person: Ana Reyes', ana]);
    // The notice on the record's page names them, where the list leaves them out.
    expect(onCitation('living_name_in_text', 'title')).toEqual(['Title names a living person: Ana Reyes', ana]);
    expect(issueProblem(privacy('living_name_in_text', 'title', citation('c1')))).toBe('Title names a living person');
  });

  it('names the living people a record leads to', () => {
    expect(problem({ kind: 'citation_about_living', detail: 'names', ...people('Ana Reyes') })).toBe('Names a living person: Ana Reyes');
    expect(problem({ kind: 'citation_about_living', detail: 'backs', ...people('Ana Reyes') })).toBe(
      'Backs a fact or relationship of a living person: Ana Reyes',
    );
    expect(problem({ kind: 'note_about_living', ...people('Ana Reyes') })).toBe('Links to a living person: Ana Reyes');
    expect(problem({ kind: 'photo_original', ...people('Ana Reyes') })).toBe('Holds the original photo of a living person: Ana Reyes');
    // The unnamed sort first, as the server gives them.
    expect(problem({ kind: 'citation_about_living', detail: 'names', ...people('', 'Ana Reyes', 'Ben Cruz') })).toBe(
      'Names living people: Unnamed person, Ana Reyes and Ben Cruz',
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
