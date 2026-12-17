import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, TestRequest, provideHttpClientTesting } from '@angular/common/http/testing';
import { Router, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { routes } from '../app.routes';
import { PersonListItem, PersonListResult } from '../core/models';
import { clearOverlays, findButton, openMenuFrom, typeInto } from '../testing/dialog';
import { openRequest } from '../testing/http';
import { peopleColumnsKey } from './people.page';

const person = (id: string, name: string | null, more: Partial<PersonListItem> = {}): PersonListItem => ({
  id,
  sex: 'male',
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
  facets: { sex: { male: results.length, female: 0, other: 0, unknown: 0 }, status: { living: 0, deceased: results.length } },
  ...more,
});

/** The address's query parameters. */
const address = () => TestBed.inject(Router).parseUrl(TestBed.inject(Router).url).queryParams;

/** The names the list shows, in order. */
const names = (root: HTMLElement) => Array.from(root.querySelectorAll('.people tbody a')).map((a) => a.textContent!.trim());
const headers = (root: HTMLElement) => Array.from(root.querySelectorAll('.people th')).map((th) => th.textContent!.trim());
const firstRow = (root: HTMLElement) => Array.from(root.querySelectorAll('.people tbody tr:first-child td')).map((td) => td.textContent!.trim());

/** The parameters of a list request, each value as a string or, repeated, as a list. */
function paramsOf(request: TestRequest): Record<string, string | string[]> {
  const params = request.request.params;
  return Object.fromEntries(params.keys().map((k) => [k, params.getAll(k)!.length > 1 ? params.getAll(k)! : params.get(k)!]));
}

/** Waits for the one list request still open. */
const listRequest = (http: HttpTestingController) => openRequest(http, (r) => r.url === '/api/persons/list');

/** Waits for the one request still open for the surnames to pick from, with this find text. */
const surnamesRequest = (http: HttpTestingController, find: string | null) =>
  openRequest(http, (r) => r.url === '/api/persons/list/surnames' && r.params.get('find') === find);

/** The surname editor's options, each as it reads. */
const listedSurnames = () =>
  Array.from(document.body.querySelectorAll('ul[aria-label="Surnames"] li')).map((li) => li.textContent!.replace(/\s+/g, ' ').trim());

/** Opens the People page at `url`, signed in with `role`. */
async function openPeoplePage(url: string, role = 'editor') {
  await TestBed.configureTestingModule({
    providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter(routes)],
  }).compileComponents();
  const http = TestBed.inject(HttpTestingController);
  const harness = await RouterTestingHarness.create();
  const navigation = harness.navigateByUrl(url);
  await vi.waitFor(() => http.expectOne('/api/auth/me').flush({ userId: 'u1', userName: 'owner', role }));
  await navigation;
  const root = harness.routeNativeElement as HTMLElement;

  /** Answers the open list request and draws the result, and gives the parameters it was sent with. */
  async function answer(body: PersonListResult | null): Promise<Record<string, string | string[]>> {
    const request = await listRequest(http);
    const params = paramsOf(request);
    if (body) {
      request.flush(body);
    } else {
      request.flush(null, { status: 500, statusText: 'Server Error' });
    }
    await harness.fixture.whenStable();
    harness.detectChanges();
    return params;
  }

  return { http, harness, root, answer };
}

describe('PeoplePage', () => {
  beforeEach(() => localStorage.removeItem(peopleColumnsKey));
  afterEach(() => clearOverlays());

  it('lists the newest people first with the default columns, and leads to a new one', async () => {
    const { root, answer } = await openPeoplePage('/persons');
    const params = await answer(
      page([
        person('p1', 'Juan Alagon'),
        person('p2', null, { sex: 'unknown', lifeStatus: { status: 'living', reason: 'no_dates', year: null } }),
      ]),
    );
    expect(params).toEqual({ pageSize: '50' });
    expect(names(root)).toEqual(['Juan Alagon', 'Unnamed person']);
    expect(headers(root)).toEqual(['Name', 'Sex', 'Status', 'Based on']);
    expect(firstRow(root)).toEqual(['JAJuan Alagon', 'Male', 'Deceased', 'Death recorded']);
    expect(root.querySelector('.people tbody a')?.getAttribute('href')).toBe('/persons/p1');
    expect(root.querySelector('.range')?.textContent?.trim()).toBe('1–2 of 2 people');
    const add = Array.from(root.querySelectorAll('a')).find((a) => a.textContent?.trim() === 'New person');
    expect(add?.getAttribute('href')).toBe('/persons/new');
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
    expect(root.textContent).toContain('Could not load the people. Try again.');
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
      'Sex',
      'Status',
      'Based on',
      'Born',
      'Died',
      'Citations',
      'Unsourced facts',
      'Parents',
      'Added',
    ]);
    items()[3].click();
    items()[2].click();
    await vi.waitFor(() => expect(headers(root)).toEqual(['Name', 'Sex', 'Status', 'Born']));
    expect(firstRow(root)[3]).toBe('bapt. 1885');
    expect(JSON.parse(localStorage.getItem(peopleColumnsKey)!)).toEqual(['sex', 'status', 'born']);
  });

  it('gives a viewer no status filter or columns', async () => {
    // A link an editor shared, with a status filter and order, asks for neither.
    const { root, answer } = await openPeoplePage('/persons?status=living&sort=status&sex=male', 'viewer');
    const sent = await answer(page([person('p1', 'Juan Alagon', { lifeStatus: null })], { facets: { sex: { male: 1 }, status: null } }));
    expect(sent).toEqual({ sex: 'male', pageSize: '50' });
    expect(headers(root)).toEqual(['Name', 'Sex']);
    expect(root.querySelector('[aria-label="Filter by status"]')).toBeNull();
    expect(root.querySelector('[aria-label="Sex: Male"]')).not.toBeNull();
    expect(Array.from(root.querySelectorAll('a')).some((a) => a.textContent?.trim() === 'New person')).toBe(false);
  });
});
