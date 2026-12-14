import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Router, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { routes } from '../app.routes';
import { findButton, typeInto } from '../testing/dialog';
import { openRequest, pendingRequest } from '../testing/http';

const hit = (id: string, name: string | null) => ({
  id,
  sex: 'male',
  livingStatus: null,
  parentPlaceId: null,
  untrusted: { nameAsWritten: name, writtenAs: null, writtenInSourceTitle: null },
});

/** The search box's text. */
const searchBox = () => document.body.querySelector<HTMLInputElement>('#people-search')!.value;

/** The search the address names, or null when it names none. */
const addressSearch = () => TestBed.inject(Router).parseUrl(TestBed.inject(Router).url).queryParams['q'] ?? null;

/** The names the list shows, in order. */
const names = (root: HTMLElement) => Array.from(root.querySelectorAll('.people a')).map((a) => a.textContent!.trim());

/** Opens the People page at `url`, signed in. */
async function openPeoplePage(url: string): Promise<{ http: HttpTestingController; harness: RouterTestingHarness; root: HTMLElement }> {
  await TestBed.configureTestingModule({
    providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter(routes)],
  }).compileComponents();
  const http = TestBed.inject(HttpTestingController);
  const harness = await RouterTestingHarness.create();
  const navigation = harness.navigateByUrl(url);
  await vi.waitFor(() => http.expectOne('/api/auth/me').flush({ userId: 'u1', userName: 'owner', role: 'editor' }));
  await navigation;
  return { http, harness, root: harness.routeNativeElement as HTMLElement };
}

describe('PeoplePage', () => {
  let http: HttpTestingController;
  let root: HTMLElement;
  let harness: RouterTestingHarness;

  beforeEach(async () => {
    ({ http, harness, root } = await openPeoplePage('/persons'));
  });

  async function answerRecent(body: object): Promise<void> {
    (await pendingRequest(http, '/api/persons?limit=50')).flush(body);
    harness.detectChanges();
  }

  it('lists the persons added last, and leads to a new one', async () => {
    await answerRecent({ kind: 'person', truncated: true, results: [hit('p1', 'Juan Alagon'), hit('p2', null)] });
    expect(names(root)).toEqual(['Juan Alagon', 'Unnamed person']);
    expect(Array.from(root.querySelectorAll('.people th')).map((th) => th.textContent!.trim())).toEqual(['Name', 'Sex', 'Living']);
    expect(Array.from(root.querySelectorAll('.people tbody tr:first-child td')).map((td) => td.textContent!.trim())).toEqual([
      'Juan Alagon',
      'Male',
      'Living status unknown',
    ]);
    expect(root.querySelector('.people a')?.getAttribute('href')).toBe('/persons/p1');
    expect(root.textContent).toContain('There are more people than shown. Search to find the others.');
    const add = Array.from(root.querySelectorAll('a')).find((a) => a.textContent?.trim() === 'New person');
    expect(add?.getAttribute('href')).toBe('/persons/new');
  });

  it('says when the tree has no persons', async () => {
    await answerRecent({ kind: 'person', truncated: false, results: [] });
    expect(root.textContent).toContain('No people yet.');
  });

  it('lists the persons a search finds, and the ones added last again when the text is cleared', async () => {
    await answerRecent({ kind: 'person', truncated: false, results: [hit('p1', 'Juan Alagon')] });
    typeInto('#people-search', ' rama ');
    findButton(root, 'Search')!.click();
    (await pendingRequest(http, '/api/search?q=rama')).flush({ kind: 'person', truncated: true, results: [hit('p3', 'Aleja Ramasola')] });
    harness.detectChanges();
    expect(names(root)).toEqual(['Aleja Ramasola']);
    expect(root.textContent).toContain('More matches than shown. Narrow the search.');
    expect(root.textContent).not.toContain('Added last');

    typeInto('#people-search', '');
    findButton(root, 'Search')!.click();
    await answerRecent({ kind: 'person', truncated: false, results: [hit('p1', 'Juan Alagon')] });
    expect(names(root)).toEqual(['Juan Alagon']);
  });

  it('says when no person matches', async () => {
    await answerRecent({ kind: 'person', truncated: false, results: [hit('p1', 'Juan Alagon')] });
    typeInto('#people-search', 'zzz');
    findButton(root, 'Search')!.click();
    (await pendingRequest(http, '/api/search?q=zzz')).flush({ kind: 'person', truncated: false, results: [] });
    harness.detectChanges();
    expect(root.textContent).toContain('No people match.');
  });

  it('shows no earlier list when a search fails', async () => {
    await answerRecent({ kind: 'person', truncated: false, results: [hit('p1', 'Juan Alagon')] });
    typeInto('#people-search', 'rama');
    findButton(root, 'Search')!.click();
    (await pendingRequest(http, '/api/search?q=rama')).flush(null, { status: 500, statusText: 'Server Error' });
    harness.detectChanges();
    expect(root.textContent).toContain('The search failed. Try again.');
    expect(names(root)).toEqual([]);
  });

  it('puts a search from the box in the address, and takes a blank one out', async () => {
    await answerRecent({ kind: 'person', truncated: false, results: [hit('p1', 'Juan Alagon')] });
    typeInto('#people-search', '  maria ');
    findButton(root, 'Search')!.click();
    (await pendingRequest(http, '/api/search?q=maria')).flush({ kind: 'person', truncated: false, results: [hit('p4', 'Maria Cruz')] });
    await harness.fixture.whenStable();
    harness.detectChanges();
    expect(addressSearch()).toBe('maria');
    expect(names(root)).toEqual(['Maria Cruz']);

    typeInto('#people-search', '');
    findButton(root, 'Search')!.click();
    (await openRequest(http, '/api/persons?limit=50')).flush({ kind: 'person', truncated: false, results: [hit('p1', 'Juan Alagon')] });
    await harness.fixture.whenStable();
    harness.detectChanges();
    expect(addressSearch()).toBeNull();
    expect(names(root)).toEqual(['Juan Alagon']);
  });

  it('says when the persons added last could not be loaded', async () => {
    (await pendingRequest(http, '/api/persons?limit=50')).flush(null, { status: 500, statusText: 'Server Error' });
    harness.detectChanges();
    expect(root.textContent).toContain('Could not load the people. Try again.');
  });
});

describe('PeoplePage opened with a search in the address', () => {
  let http: HttpTestingController;
  let root: HTMLElement;
  let harness: RouterTestingHarness;

  // The recent list the page may ask for before it reads the address is left unanswered.
  beforeEach(async () => {
    ({ http, harness, root } = await openPeoplePage('/persons?q=jose'));
  });

  async function settle(): Promise<void> {
    await harness.fixture.whenStable();
    harness.detectChanges();
  }

  it('opens with the search the address names', async () => {
    (await openRequest(http, '/api/search?q=jose')).flush({
      kind: 'person',
      truncated: false,
      results: [hit('p1', 'José Alagón'), hit('p2', 'Josefa Ramasola')],
    });
    await settle();
    expect(searchBox()).toBe('jose');
    expect(names(root)).toEqual(['José Alagón', 'Josefa Ramasola']);
  });

  it("shows the address's search again after another was typed", async () => {
    (await openRequest(http, '/api/search?q=jose')).flush({ kind: 'person', truncated: false, results: [hit('p1', 'José Alagón')] });
    await settle();
    typeInto('#people-search', 'ana');
    findButton(root, 'Search')!.click();
    (await openRequest(http, '/api/search?q=ana')).flush({ kind: 'person', truncated: false, results: [hit('p3', 'Ana Reyes')] });
    await settle();
    expect(addressSearch()).toBe('ana');

    await harness.navigateByUrl('/persons?q=jose');
    (await openRequest(http, '/api/search?q=jose')).flush({ kind: 'person', truncated: false, results: [hit('p1', 'José Alagón')] });
    await settle();
    expect(searchBox()).toBe('jose');
    expect(names(root)).toEqual(['José Alagón']);
  });

  it('follows the address when its search changes', async () => {
    (await openRequest(http, '/api/search?q=jose')).flush({ kind: 'person', truncated: false, results: [hit('p1', 'José Alagón')] });
    await settle();

    await harness.navigateByUrl('/persons?q=ana');
    (await openRequest(http, '/api/search?q=ana')).flush({ kind: 'person', truncated: false, results: [hit('p3', 'Ana Reyes')] });
    await settle();
    expect(searchBox()).toBe('ana');
    expect(names(root)).toEqual(['Ana Reyes']);

    await harness.navigateByUrl('/persons');
    (await openRequest(http, '/api/persons?limit=50')).flush({ kind: 'person', truncated: false, results: [hit('p5', 'Juan Alagon')] });
    await settle();
    expect(searchBox()).toBe('');
    expect(names(root)).toEqual(['Juan Alagon']);
  });
});
