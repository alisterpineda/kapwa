import '../testing/layout';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, TestRequest, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { routes } from '../app.routes';
import { PersonView, MemoView, SearchHit } from '../core/models';
import { Toasts } from '../core/toasts';
import {
  answerDiscardQuestion,
  cancelDialog,
  clearOverlays,
  dialogDrawn,
  dialogGone,
  findButton,
  hostConfirmations,
  menuItem,
  noContent,
  typeInto,
} from '../testing/dialog';
import { pendingRequest } from '../testing/http';
import { openMemo, memo } from '../testing/memo';
import { personHit, pickPerson } from '../testing/person-picker';

const url = '/api/memos/n1';
const linksUrl = `${url}/links`;

function related(personId: string, nameAsWritten: string) {
  return { personId, sex: 'female', untrusted: { nameAsWritten } };
}

/** A memo with one link of every kind, each link's ID naming its kind. */
function linked(): MemoView {
  return memo({
    people: [{ linkId: 'lp', person: related('p1', 'Ana Cruz') }],
    facts: [{ linkId: 'lf', factId: 'f1', type: 'birth', date: null, participants: [related('p1', 'Ana Cruz')], untrusted: { value: null } }],
    relationships: [
      { linkId: 'lr', relationshipId: 'r1', relationshipType: 'birth', status: null, parent: related('p2', 'Juan Cruz'), child: related('p1', 'Ana Cruz') },
    ],
    citations: [
      { linkId: 'lc', number: 1, citationId: 'c1', sourceId: 's1', recordDate: null, untrusted: { sourceTitle: 'Loay baptisms', locator: null } },
    ],
    sources: [{ linkId: 'ls', sourceId: 's1', untrusted: { title: 'Loay baptisms' } }],
    repositories: [{ linkId: 'la', repositoryId: 'a1', untrusted: { name: 'Archivo de Bohol' } }],
    memos: [{ linkId: 'ln', memoId: 'n2', state: null, date: null, untrusted: { title: 'Searched the burials' } }],
  });
}

function hit(id: string, name: string): SearchHit {
  return { id, sex: null, lifeStatus: null, parentPlaceId: null, untrusted: { nameAsWritten: name, writtenAs: null, writtenInSourceTitle: null } };
}

function personView(id: string, overrides: Partial<PersonView> = {}): PersonView {
  return {
    id,
    sex: 'female',
    untrusted: { notes: null },
    lifeStatus: null,
    version: 1,
    names: [],
    facts: [],
    relationships: [],
    externalIds: [],
    namedIn: [],
    photo: null,
    couples: [],
    ...overrides,
  } as PersonView;
}

const ana = personView('p1', {
  facts: [
    {
      id: 'f1',
      type: 'birth',
      kind: 'event',
      untrusted: { value: null, notes: null },
      participants: [],
      date: { normalized: '1891', calendar: 'gregorian', qualifier: 'exact', sortDate: '1891-01-01' },
      order: 0,
      unsourced: true,
      citations: [],
    },
    {
      id: 'f2',
      type: 'birth',
      kind: 'event',
      untrusted: { value: null, notes: null },
      participants: [],
      date: { normalized: '1892', calendar: 'gregorian', qualifier: 'exact', sortDate: '1892-01-01' },
      order: 1,
      unsourced: true,
      citations: [],
    },
  ],
  relationships: [
    {
      id: 'r1',
      relationshipType: 'adopted',
      status: 'disproven',
      role: 'child',
      otherPerson: related('p2', 'Juan Cruz'),
      coParents: [],
      untrusted: { notes: null },
      order: 0,
      unsourced: true,
      citations: [],
    },
  ],
});

describe('MemoLinkDialog', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter(routes)],
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => clearOverlays());

  const open = (body = memo(), role = 'editor') => openMemo(http, body, role);

  const dialog = () => document.body.querySelector<HTMLElement>('app-memo-link-dialog')!;
  const box = <T extends HTMLElement = HTMLElement>(selector: string) => dialog().querySelector<T>(selector)!;
  const save = () => box<HTMLButtonElement>('button[type="submit"]').click();
  const alert = () => box('[role="alert"][hlmAlert]')?.textContent?.trim();

  /** Waits for something to be drawn, running change detection as it waits. */
  async function drawn<T>(found: () => T): Promise<T> {
    return vi.waitFor(() => {
      TestBed.tick();
      const value = found();
      expect(value).toBeTruthy();
      return value;
    });
  }

  async function openDialog(el: HTMLElement, kind?: string): Promise<void> {
    findButton(el, 'Add link')!.click();
    await dialogDrawn('app-memo-link-dialog');
    if (kind) {
      chooseKind(kind);
    }
  }

  function chooseKind(kind: string): void {
    const select = box<HTMLSelectElement>('#memo-link-kind');
    select.value = kind;
    select.dispatchEvent(new Event('change'));
    TestBed.tick();
  }

  /** Searches with the person picker and chooses the one hit. */
  async function choosePerson(id: string, name: string): Promise<void> {
    const dialog = document.body.querySelector<HTMLElement>('app-memo-link-dialog')!;
    // A person already chosen is cleared first, which brings the box back.
    dialog.querySelector<HTMLButtonElement>('button[aria-label="Clear the person"]')?.click();
    TestBed.tick();
    await pickPerson(http, dialog, name, personHit(id, name));
  }

  /** Types into the autocomplete of the dialog, skips its pause for more typing, and gives the request the search sends. */
  function search(text: string, matching: string): TestRequest {
    vi.useFakeTimers();
    try {
      typeInto('app-memo-link-dialog input[role="combobox"]', text);
      TestBed.tick();
      vi.advanceTimersByTime(250);
    } finally {
      vi.useRealTimers();
    }
    return http.expectOne(matching);
  }

  /** Searches for a source with the dialog's autocomplete and answers with the one hit, Loay baptisms. */
  function searchSource(): void {
    search('loay', '/api/search?q=loay&kind=source').flush({ kind: 'source', truncated: false, results: [hit('s1', 'Loay baptisms')] });
  }

  const options = () => Array.from(document.body.querySelectorAll<HTMLElement>('[role="option"]'));

  async function chooseOption(starting: string): Promise<void> {
    (await drawn(() => options().find((o) => o.textContent!.trim().startsWith(starting))))!.click();
    TestBed.tick();
  }

  /** Saves, expects the one request with these links, and answers it and the page's reload. */
  async function saved(links: object[]): Promise<void> {
    save();
    const post = http.expectOne(linksUrl);
    expect(post.request.method).toBe('POST');
    expect(post.request.body).toEqual({ links });
    post.flush({ ids: links.map((_, i) => `new${i}`) });
    (await pendingRequest(http, url)).flush(memo());
    await vi.waitFor(() => {
      TestBed.tick();
      expect(dialog()).toBeNull();
    });
  }

  const memoItem = { id: 'n2', state: null, date: null, addedAt: '2026-12-01T00:00:00Z', people: [], factIds: [], relationshipIds: [], untrusted: { title: 'Searched the burials' } };
  const citation = { citationId: 'c1', sourceId: 's1', createdAt: '2026-01-01T00:00:00Z', date: null, personIds: [], untrusted: { sourceTitle: 'Loay book', locator: null, names: [] } };

  it.each(['citationId', 'personId', 'factOrRelationship', 'sourceId', 'repositoryId', 'memoId'])(
    'closes without asking after a change of kind to %s',
    async (kind) => {
      hostConfirmations();
      await openDialog(await open(), kind);
      cancelDialog('app-memo-link-dialog');
      await dialogGone('app-memo-link-dialog');
    },
  );

  it('closes without asking after a search with nothing chosen', async () => {
    hostConfirmations();
    await openDialog(await open(), 'sourceId');
    searchSource();
    cancelDialog('app-memo-link-dialog');
    await dialogGone('app-memo-link-dialog');
  });

  it.each<[string, () => Promise<void>]>([
    ['personId', () => choosePerson('p1', 'Ana Cruz')],
    [
      'sourceId',
      async () => {
        searchSource();
        await chooseOption('Loay baptisms');
      },
    ],
    [
      'repositoryId',
      async () => {
        search('bohol', '/api/search?q=bohol&kind=repository').flush({ kind: 'repository', truncated: false, results: [hit('a1', 'Archivo de Bohol')] });
        await chooseOption('Archivo de Bohol');
      },
    ],
    [
      'memoId',
      async () => {
        search('bur', '/api/memos/list?q=bur&pageSize=8').flush({ results: [memoItem], total: 1, page: 1, pageSize: 8 });
        await chooseOption('Searched the burials');
      },
    ],
    [
      'citationId',
      async () => {
        const citations = search('Loay', '/api/citations?q=Loay&limit=8');
        (await vi.waitFor(() => http.expectOne('/api/search?q=Loay&kind=source&limit=3'))).flush({ kind: 'source', truncated: false, results: [] });
        citations.flush({ truncated: false, results: [citation] });
        await chooseOption('Loay book');
      },
    ],
  ])('asks before closing once something is chosen under %s', async (kind, choose) => {
    hostConfirmations();
    await openDialog(await open(), kind);
    await choose();
    cancelDialog('app-memo-link-dialog');
    await answerDiscardQuestion('Discard');
    await dialogGone('app-memo-link-dialog');
    http.expectNone(linksUrl);
  });

  it('names the child of an event the person is on only as a parent', async () => {
    const birthOf = (id: string, ...children: ReturnType<typeof related>[]): PersonView['facts'][number] => ({
      ...ana.facts[0],
      id,
      date: null,
      participants: [
        { ...related('p1', 'Ana Cruz'), role: 'parent', untrusted: { nameAsWritten: 'Ana Cruz', roleAsWritten: null } },
        { ...related('p2', 'Juan Cruz'), role: 'parent', untrusted: { nameAsWritten: 'Juan Cruz', roleAsWritten: null } },
        ...children.map((child) => ({ ...child, role: 'child', untrusted: { ...child.untrusted, roleAsWritten: null } })),
      ],
    });
    const el = await open();
    await openDialog(el, 'factOrRelationship');
    await choosePerson('p1', 'Ana Cruz');
    (await pendingRequest(http, '/api/persons/p1')).flush(
      personView('p1', { facts: [birthOf('f1', related('p3', 'Rosa Cruz')), birthOf('f2', related('p4', 'Luis Cruz')), birthOf('f3')] }),
    );
    await drawn(() => box('hlm-radio-group'));
    expect(Array.from(dialog().querySelectorAll('hlm-radio-group label'), (l) => l.textContent!.trim())).toEqual([
      'Birth of Rosa Cruz',
      'Birth of Luis Cruz',
      'Birth of a child',
    ]);
  });

  it("links a person by the person's ID, after saying to choose one", async () => {
    const el = await open();
    await openDialog(el);
    expect(Array.from(box<HTMLSelectElement>('#memo-link-kind').options, (o) => o.textContent!.trim())).toEqual([
      'Person',
      'Fact or relationship',
      'Citation',
      'Source',
      'Repository',
      'Memo',
    ]);
    expect(findButton(dialog(), 'New person')).toBeUndefined();
    save();
    TestBed.tick();
    http.expectNone(linksUrl);
    expect(alert()).toBe('Choose a person.');

    await choosePerson('p1', 'Ana Cruz');
    await saved([{ personId: 'p1' }]);
  });

  it('links a fact or a relationship of a chosen person by its own ID', async () => {
    const el = await open();
    await openDialog(el, 'factOrRelationship');
    save();
    TestBed.tick();
    expect(alert()).toBe('Choose a person.');

    await choosePerson('p1', 'Ana Cruz');
    (await pendingRequest(http, '/api/persons/p1')).flush(ana);
    await drawn(() => dialog().querySelector('hlm-radio'));
    expect(Array.from(dialog().querySelectorAll('hlm-radio-group label'), (l) => l.textContent!.replace(/\s+/g, ' ').trim())).toEqual([
      'Birth: 1891',
      'Birth: 1892',
      'Daughter of Juan Cruz (adopted) disproven',
    ]);
    save();
    TestBed.tick();
    http.expectNone(linksUrl);
    expect(alert()).toBe('Choose a fact or relationship.');

    box('label[for="memo-link-choice-f2"]').click();
    TestBed.tick();
    await saved([{ factId: 'f2' }]);

    await openDialog(el, 'factOrRelationship');
    await choosePerson('p1', 'Ana Cruz');
    (await pendingRequest(http, '/api/persons/p1')).flush(ana);
    (await drawn(() => box('label[for="memo-link-choice-r1"]'))).click();
    TestBed.tick();
    await saved([{ relationshipId: 'r1' }]);
  });

  it('drops the choice and any late answer when the person changes, and says when a person cannot be loaded', async () => {
    const el = await open();
    await openDialog(el, 'factOrRelationship');
    await choosePerson('p1', 'Ana Cruz');
    const first = await pendingRequest(http, '/api/persons/p1');
    await choosePerson('p3', 'Luis Cruz');
    const second = await pendingRequest(http, '/api/persons/p3');
    expect(first.cancelled).toBe(true);
    second.flush({ code: 'boom', message: 'no' }, { status: 500, statusText: 'Server Error' });
    await drawn(() => dialog().textContent!.includes("Could not load this person's facts and relationships."));
    expect(dialog().querySelector('hlm-radio')).toBeNull();

    await choosePerson('p1', 'Ana Cruz');
    (await pendingRequest(http, '/api/persons/p1')).flush(ana);
    (await drawn(() => box('label[for="memo-link-choice-f1"]'))).click();
    TestBed.tick();
    await choosePerson('p4', 'Rosa Cruz');
    (await pendingRequest(http, '/api/persons/p4')).flush(personView('p4'));
    await drawn(() => dialog().textContent!.includes('No facts or relationships recorded.'));
    save();
    TestBed.tick();
    http.expectNone(linksUrl);
    expect(alert()).toBe('Choose a fact or relationship.');
  });

  it('links two citations in one request, in the order chosen', async () => {
    const el = await open();
    await openDialog(el, 'citationId');
    save();
    TestBed.tick();
    expect(alert()).toBe('Choose a citation.');

    for (const [text, id] of [
      ['Loay', 'c2'],
      ['Baclayon', 'c1'],
    ]) {
      const citations = search(text, `/api/citations?q=${text}&limit=8`);
      (await vi.waitFor(() => http.expectOne(`/api/search?q=${text}&kind=source&limit=3`))).flush({ kind: 'source', truncated: false, results: [] });
      citations.flush({
        truncated: false,
        results: [{ citationId: id, sourceId: 's1', createdAt: '2026-01-01T00:00:00Z', date: null, personIds: [], untrusted: { sourceTitle: `${text} book`, locator: null, names: [] } }],
      });
      await chooseOption(`${text} book`);
    }
    await saved([{ citationId: 'c2' }, { citationId: 'c1' }]);
  });

  it('links a source, and keeps the dialog open with the message when the server refuses it', async () => {
    const el = await open();
    await openDialog(el, 'sourceId');
    searchSource();
    await chooseOption('Loay baptisms');
    save();
    const post = http.expectOne(linksUrl);
    expect(post.request.body).toEqual({ links: [{ sourceId: 's1' }] });
    post.flush({ code: 'already_linked', message: 'The memo already links to it.' }, { status: 409, statusText: 'Conflict' });
    await drawn(() => alert() === 'The memo already links to it.');

    await saved([{ sourceId: 's1' }]);
  });

  it('links a repository, and nothing chosen under another kind or since typed over', async () => {
    const el = await open();
    await openDialog(el, 'sourceId');
    searchSource();
    await chooseOption('Loay baptisms');
    chooseKind('repositoryId');
    save();
    TestBed.tick();
    expect(alert()).toBe('Choose a repository.');

    search('bohol', '/api/search?q=bohol&kind=repository').flush({ kind: 'repository', truncated: false, results: [hit('a1', 'Archivo de Bohol')] });
    await chooseOption('Archivo de Bohol');
    typeInto('app-memo-link-dialog input[role="combobox"]', 'x');
    TestBed.tick();
    save();
    TestBed.tick();
    http.expectNone(linksUrl);
    expect(alert()).toBe('Choose a repository.');

    search('archivo', '/api/search?q=archivo&kind=repository').flush({ kind: 'repository', truncated: false, results: [hit('a1', 'Archivo de Bohol')] });
    await chooseOption('Archivo de Bohol');
    await saved([{ repositoryId: 'a1' }]);
  });

  it('links another memo, and does not offer the memo itself', async () => {
    const el = await open();
    await openDialog(el, 'memoId');
    save();
    TestBed.tick();
    expect(alert()).toBe('Choose a memo.');

    const item = (id: string, title: string) => ({ id, state: null, date: null, addedAt: '2026-12-01T00:00:00Z', people: [], factIds: [], relationshipIds: [], untrusted: { title } });
    search('bur', '/api/memos/list?q=bur&pageSize=8').flush({
      results: [item('n1', 'When was Ana born?'), item('n2', 'Searched the burials')],
      total: 2,
      page: 1,
      pageSize: 8,
    });
    await drawn(() => options().length > 0);
    expect(options().map((o) => o.textContent!.trim())).toEqual(['Searched the burials']);
    await chooseOption('Searched the burials');
    await saved([{ memoId: 'n2' }]);
  });

  it("removes each row's link by its link ID", async () => {
    const el = await open(linked());
    for (const [section, linkId] of [
      ['.people li', 'lp'],
      ['.facts li:nth-child(1)', 'lf'],
      ['.facts li:nth-child(2)', 'lr'],
      ['.cited li', 'lc'],
      ['.sources li', 'ls'],
      ['.repositories li', 'la'],
      ['.related li', 'ln'],
    ]) {
      menuItem(el.querySelector(section)!, 'Remove link')!.click();
      const request = http.expectOne(`${linksUrl}/${linkId}`);
      expect(request.request.method).toBe('DELETE');
      request.flush(null, noContent);
      (await pendingRequest(http, url)).flush(linked());
      await drawn(() => el.querySelector('.related li'));
    }
  });

  it('says in a toast when a link cannot be removed', async () => {
    const error = vi.spyOn(TestBed.inject(Toasts), 'error');
    const el = await open(linked());
    menuItem(el.querySelector('.people li')!, 'Remove link')!.click();
    http.expectOne(`${linksUrl}/lp`).flush({ code: 'record_not_found', message: 'That link is gone.' }, { status: 404, statusText: 'Not Found' });
    expect(error).toHaveBeenCalledWith('Could not remove the link', 'That link is gone.');
  });

  it('offers a viewer neither Add link nor any row menu', async () => {
    const el = await open(linked(), 'viewer');
    expect(el.querySelector('.related li')).not.toBeNull();
    expect(findButton(el, 'Add link')).toBeUndefined();
    expect(el.querySelector('button.row-menu')).toBeNull();
  });
});
