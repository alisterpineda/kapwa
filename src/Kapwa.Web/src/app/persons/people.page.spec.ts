import { HttpTestingController } from '@angular/common/http/testing';
import { PersonListItem, PersonListResult } from '../core/models';
import { clearOverlays, dialogDrawn, findButton, openMenuFrom, typeInto } from '../testing/dialog';
import { openRequest } from '../testing/http';
import { address, openListPage, paramsOf } from '../testing/list-page';
import { peopleColumnsKey } from './people.page';

const person = (id: string, name: string | null, more: Partial<PersonListItem> = {}): PersonListItem => ({
  id,
  sex: 'male',
  photoKey: null,
  lifeStatus: { status: 'deceased', reason: 'death', year: null },
  born: { year: 1880, fact: 'birth' },
  died: { year: 1950, fact: 'death' },
  citations: 2,
  unsourcedFacts: 0,
  parents: 1,
  addedAt: '2026-12-01T10:00:00Z',
  untrusted: { nameAsWritten: name, writtenAs: null, writtenInSourceTitle: null },
  ...more,
});

const page = (results: PersonListItem[], more: Partial<PersonListResult> = {}): PersonListResult => ({
  results,
  total: results.length,
  page: 1,
  pageSize: 50,
  facets: { sex: { male: results.length, female: 0, other: 0, unknown: 0 }, status: { living: 0, deceased: results.length, unknown: 0 } },
  ...more,
});

/** The names the list shows, in order. */
const names = (root: HTMLElement) => Array.from(root.querySelectorAll('.people tbody a')).map((a) => a.textContent!.trim());
const headers = (root: HTMLElement) => Array.from(root.querySelectorAll('.people th')).map((th) => th.textContent!.trim());
const firstRow = (root: HTMLElement) => Array.from(root.querySelectorAll('.people tbody tr:first-child td')).map((td) => td.textContent!.trim());

/** Waits for the one request still open for the surnames to pick from, with this find text. */
const surnamesRequest = (http: HttpTestingController, find: string | null) =>
  openRequest(http, (r) => r.url === '/api/persons/list/surnames' && r.params.get('find') === find);

/** The surname editor's options, each as it reads. */
const listedSurnames = () =>
  Array.from(document.body.querySelectorAll('ul[aria-label="Surnames"] li')).map((li) => li.textContent!.replace(/\s+/g, ' ').trim());

/** Opens the People page at `url`, signed in with `role`. */
const openPeoplePage = (url: string, role = 'editor') => openListPage<PersonListResult>(url, '/api/persons/list', role);

describe('PeoplePage', () => {
  beforeEach(() => localStorage.removeItem(peopleColumnsKey));
  afterEach(() => clearOverlays());

  it('lists the newest people first with the default columns, and leads to a new one', async () => {
    const { root, answer } = await openPeoplePage('/persons');
    const params = await answer(
      page([
        person('p1', 'Juan Alagon'),
        person('p2', null, { born: null, died: null, lifeStatus: { status: 'unknown', reason: 'no_dates', year: null } }),
      ]),
    );
    expect(params).toEqual({ pageSize: '50' });
    expect(names(root)).toEqual(['Juan Alagon', 'Unnamed person']);
    expect(headers(root)).toEqual(['Name', 'Born', 'Died', 'Status']);
    expect(firstRow(root)).toEqual(['JAJuan Alagon', '1880', '1950', 'Deceased']);
    const second = Array.from(root.querySelectorAll('.people tbody tr:nth-child(2) td')).map((td) => td.textContent!.trim());
    expect(second.slice(1)).toEqual(['—', '—', 'Unknown']);
    expect(root.querySelector('.people tbody a')?.getAttribute('href')).toBe('/persons/p1');
    expect(root.querySelector('.range')?.textContent?.trim()).toBe('1–2 of 2 people');
    findButton(root, 'New person')!.click();
    await dialogDrawn('app-new-person-dialog');
  });

  it("shows a person's photo in place of their initials when they have one", async () => {
    const { root, answer } = await openPeoplePage('/persons');
    await answer(page([person('p1', 'Juan Alagon', { photoKey: 'abc123' }), person('p2', 'Maria Alagon')]));
    const avatars = Array.from(root.querySelectorAll('.people tbody [data-slot="avatar"]'));
    expect(avatars.map((a) => a.querySelector('img')?.getAttribute('src') ?? null)).toEqual(['/api/persons/p1/photo/abc123', null]);
    expect(avatars[1].textContent?.trim()).toBe('MA');
  });

  it('says when the tree has no people', async () => {
    const { root, answer } = await openPeoplePage('/persons');
    await answer(page([]));
    expect(root.textContent).toContain('No people yet.');
    expect(findButton(root, 'Clear search and filters')).toBeUndefined();
  });

  it('says when the people could not be loaded', async () => {
    const { root, answer } = await openPeoplePage('/persons');
    await answer(null);
    expect(root.querySelector('[role="alert"]')?.textContent).toContain('Could not load the people.');
    expect(findButton(root, 'Try again')).toBeDefined();
  });

  it('loads the people when Try again is pressed after a failure', async () => {
    const { root, answer, harness } = await openPeoplePage('/persons?q=jose');
    await answer(null);

    findButton(root, 'Try again')!.click();
    await harness.fixture.whenStable();
    harness.detectChanges();
    expect(root.querySelector('[role="alert"]')).toBeNull();

    expect((await answer(page([person('p1', 'José Alagón')])))['q']).toBe('jose');
    expect(names(root)).toEqual(['José Alagón']);
  });

  it('searches as the address says, and puts a search from the box in the address', async () => {
    const { root, answer, harness } = await openPeoplePage('/persons?q=jose');
    expect((await answer(page([person('p1', 'José Alagón')])))['q']).toBe('jose');
    expect(root.querySelector<HTMLInputElement>('#people-search')!.value).toBe('jose');

    typeInto('#people-search', '  maria ');
    root.querySelector<HTMLInputElement>('#people-search')!.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter' }));
    expect((await answer(page([person('p4', 'Maria Cruz')])))['q']).toBe('maria');
    expect(address()['q']).toBe('maria');
    expect(names(root)).toEqual(['Maria Cruz']);

    await harness.navigateByUrl('/persons');
    expect((await answer(page([person('p1', 'Juan Alagon')])))['q']).toBeUndefined();
    expect(root.querySelector<HTMLInputElement>('#people-search')!.value).toBe('');
  });

  it('sorts by a header ascending first, then flips it', async () => {
    const { root, answer } = await openPeoplePage('/persons');
    await answer(page([person('p1', 'Juan Alagon')]));
    expect(root.querySelector('th[aria-sort="none"]')?.textContent?.trim()).toBe('Name');

    findButton(root, 'Name')!.click();
    expect(await answer(page([person('p1', 'Juan Alagon')]))).toEqual({ sort: 'name', pageSize: '50' });
    expect(root.querySelector('.people th')?.getAttribute('aria-sort')).toBe('ascending');

    findButton(root, 'Name')!.click();
    expect(await answer(page([person('p1', 'Juan Alagon')]))).toEqual({ sort: 'name', dir: 'desc', pageSize: '50' });
    expect(root.querySelector('.people th')?.getAttribute('aria-sort')).toBe('descending');
    expect(address()).toEqual({ sort: 'name', dir: 'desc' });
  });

  it('sends the filters the address names, shows each, and Reset clears them and the search', async () => {
    const { root, answer } = await openPeoplePage('/persons?q=al&sex=female&born=before:1900&surname.not=Cruz&surname.not=Bautista&parents=none&sort=born');
    expect(await answer(page([person('p1', 'Juan Alagon')]))).toEqual({
      q: 'al',
      sex: 'female',
      born: 'before:1900',
      'surname.not': ['Cruz', 'Bautista'],
      parents: 'none',
      sort: 'born',
      pageSize: '50',
    });
    const chips = Array.from(root.querySelectorAll('ul[aria-label="Filters"] > li')).map((li) => li.textContent!.replace(/\s+/g, ' ').trim());
    expect(chips).toEqual(['Born before 1900', 'Surname is none of Cruz, Bautista', 'Parents has none']);
    expect(root.querySelector('[aria-label="Sex: Female"]')).not.toBeNull();

    findButton(root, 'Reset')!.click();
    expect(await answer(page([person('p1', 'Juan Alagon')]))).toEqual({ sort: 'born', pageSize: '50' });
    expect(address()).toEqual({ sort: 'born' });
    expect(root.querySelector('ul[aria-label="Filters"]')).toBeNull();
    expect(root.querySelector<HTMLInputElement>('#people-search')!.value).toBe('');
  });

  it('sends a range of years, more than one of a facet, an order and a page as the address names them', async () => {
    const { answer } = await openPeoplePage('/persons?sex=male,female&status=living&born=between:1850-1900&died=unknown&unsourced=has&sort=born&dir=desc&page=3');
    expect(await answer(page([person('p1', 'Juan Alagon')], { total: 120, page: 3 }))).toEqual({
      sex: 'male,female',
      status: 'living',
      born: 'between:1850-1900',
      died: 'unknown',
      unsourced: 'has',
      sort: 'born',
      dir: 'desc',
      page: '3',
      pageSize: '50',
    });
  });

  it('leaves out what it cannot read in the address, and the defaults', async () => {
    const { root, answer } = await openPeoplePage('/persons?sex=male,alien&born=between:1900-1850&died=before:x&parents=maybe&sort=shoe&dir=desc&page=-1');
    expect(await answer(page([person('p1', 'Juan Alagon')]))).toEqual({ sex: 'male', pageSize: '50' });
    expect(root.querySelector('ul[aria-label="Filters"]')).toBeNull();
  });

  it('keeps the oldest people first when the address asks for that order', async () => {
    const { answer } = await openPeoplePage('/persons?sort=added&dir=asc');
    expect(await answer(page([person('p1', 'Juan Alagon')]))).toEqual({ sort: 'added', dir: 'asc', pageSize: '50' });
  });

  it('keeps a filter that is not filled in out of the address', async () => {
    const { http, root, answer, harness } = await openPeoplePage('/persons');
    await answer(page([person('p1', 'Juan Alagon')]));
    openMenuFrom(findButton(root, 'Filter')!)
      .find((b) => b.textContent!.trim() === 'Born')!
      .click();
    await harness.fixture.whenStable();
    harness.detectChanges();
    expect(root.querySelector('ul[aria-label="Filters"]')?.textContent).toContain('Born');
    expect(address()).toEqual({});
    http.expectNone((r) => r.url === '/api/persons/list');
  });

  it('takes a filter away with its ×', async () => {
    const { root, answer } = await openPeoplePage('/persons?died=unknown&citations=has');
    await answer(page([person('p1', 'Juan Alagon')]));
    root.querySelector<HTMLButtonElement>('[aria-label="Remove the died filter"]')!.click();
    expect(await answer(page([person('p1', 'Juan Alagon')]))).toEqual({ citations: 'has', pageSize: '50' });
  });

  it('adds a filter that needs no value straight to the address', async () => {
    const { root, answer } = await openPeoplePage('/persons');
    await answer(page([person('p1', 'Juan Alagon')]));
    const offered = openMenuFrom(findButton(root, 'Filter')!);
    expect(offered.map((b) => b.textContent!.trim())).toEqual(['Surname', 'Born', 'Died', 'Unsourced facts', 'Parents', 'Citations']);
    offered.find((b) => b.textContent!.trim() === 'Unsourced facts')!.click();
    expect((await answer(page([person('p1', 'Juan Alagon')])))['unsourced']).toBe('has');
  });

  it('offers the surnames under the other filters, narrowed by the find box', async () => {
    const { http, root, answer } = await openPeoplePage('/persons?sex=female&sort=name&surname=Cruz');
    await answer(page([person('p1', 'Juan Alagon')]));
    root.querySelector<HTMLButtonElement>('ul[aria-label="Filters"] li button')!.click();

    const first = await surnamesRequest(http, null);
    expect(paramsOf(first)).toEqual({ sex: 'female' });
    first.flush({ surnames: [{ count: 3, untrusted: { surname: 'Réyes' } }] });
    await vi.waitFor(() => expect(document.body.textContent).toContain('Réyes'));
    // The picked surname the server did not offer is listed first, with no count.
    expect(listedSurnames()).toEqual(['Cruz', 'Réyes 3']);

    typeInto('input[aria-label="Find a surname"]', 'rey');
    const narrowed = await surnamesRequest(http, 'rey');
    expect(paramsOf(narrowed)).toEqual({ sex: 'female', find: 'rey' });
    narrowed.flush({ surnames: [{ count: 3, untrusted: { surname: 'Réyes' } }] });
    await vi.waitFor(() => expect(listedSurnames()).toEqual(['Réyes 3']));
  });

  it('unticks a picked surname however the server spells it, and starts each editing with an empty find box', async () => {
    const { http, root, answer } = await openPeoplePage('/persons?surname=Reyes');
    await answer(page([person('p1', 'Juan Reyes')]));
    const chip = () => root.querySelector<HTMLButtonElement>('ul[aria-label="Filters"] li button')!;
    chip().click();
    (await surnamesRequest(http, null)).flush({ surnames: [{ count: 3, untrusted: { surname: 'Réyes' } }] });
    await vi.waitFor(() => expect(listedSurnames()).toEqual(['Réyes 3']));

    document.body.querySelector<HTMLElement>('ul[aria-label="Surnames"] li [role="checkbox"]')!.click();
    await vi.waitFor(() => expect(address()['surname']).toBeUndefined());

    typeInto('input[aria-label="Find a surname"]', 'rey');
    await surnamesRequest(http, 'rey');
    chip().click();
    await vi.waitFor(() => expect(document.body.querySelector('input[aria-label="Find a surname"]')).toBeNull());
    chip().click();
    await surnamesRequest(http, null);
    expect(document.body.querySelector<HTMLInputElement>('input[aria-label="Find a surname"]')!.value).toBe('');
  });

  it('offers a way out when nothing matches', async () => {
    const { root, answer } = await openPeoplePage('/persons?q=zzz&sex=other');
    await answer(page([]));
    expect(root.textContent).toContain('No people match');
    findButton(root, 'Clear search and filters')!.click();
    expect(await answer(page([person('p1', 'Juan Alagon')]))).toEqual({ pageSize: '50' });
  });

  it('pages through a long list', async () => {
    const { root, answer } = await openPeoplePage('/persons');
    await answer(page([person('p1', 'Juan Alagon')], { total: 120 }));
    expect(root.querySelector('.range')?.textContent?.trim()).toBe('1–50 of 120 people');
    expect(root.querySelector<HTMLButtonElement>('[aria-label="Previous page"]')!.disabled).toBe(true);
    root.querySelector<HTMLButtonElement>('[aria-label="Next page"]')!.click();
    expect((await answer(page([person('p51', 'Ana Reyes')], { total: 120, page: 2 })))['page']).toBe('2');
    expect(root.querySelector('.range')?.textContent?.trim()).toBe('51–100 of 120 people');
  });

  it('shows the columns picked in the Columns menu, and keeps them', async () => {
    const { root, answer } = await openPeoplePage('/persons');
    await answer(page([person('p1', 'Juan Alagon', { born: { year: 1885, fact: 'baptism' } })]));
    const items = () => Array.from(document.body.querySelectorAll<HTMLButtonElement>('button[hlmDropdownMenuCheckbox]'));
    findButton(root, 'Columns')!.click();
    expect(items().map((b) => b.textContent!.trim())).toEqual([
      'Born',
      'Died',
      'Status',
      'Sex',
      'Citations',
      'Unsourced facts',
      'Parents',
      'Added',
    ]);
    items()[3].click();
    items()[1].click();
    await vi.waitFor(() => expect(headers(root)).toEqual(['Name', 'Born', 'Status', 'Sex']));
    expect(firstRow(root)[1]).toBe('bapt. 1885');
    expect(JSON.parse(localStorage.getItem(peopleColumnsKey)!)).toEqual(['born', 'status', 'sex']);
  });

  it('gives a viewer the status filter and column, and no New person', async () => {
    const { root, answer } = await openPeoplePage('/persons?status=living&sort=status', 'viewer');
    const sent = await answer(page([person('p1', 'Juan Alagon')]));
    expect(sent).toEqual({ status: 'living', sort: 'status', pageSize: '50' });
    expect(root.querySelector('[aria-label="Status: Living"]')).not.toBeNull();
    expect(headers(root)).toEqual(['Name', 'Born', 'Died', 'Status']);
    expect(findButton(root, 'New person')).toBeUndefined();
  });

  it('gives a guest no status filter or columns', async () => {
    // A link an editor shared, with a status filter and order, asks for neither.
    const { root, answer } = await openPeoplePage('/persons?status=living&sort=status&sex=male', 'guest');
    const sent = await answer(page([person('p1', 'Juan Alagon', { lifeStatus: null })], { facets: { sex: { male: 1 }, status: null } }));
    expect(sent).toEqual({ sex: 'male', pageSize: '50' });
    expect(headers(root)).toEqual(['Name', 'Born', 'Died']);
    expect(root.querySelector('[aria-label="Filter by status"]')).toBeNull();
    expect(root.querySelector('[aria-label="Sex: Male"]')).not.toBeNull();
    expect(findButton(root, 'New person')).toBeUndefined();
  });
});
