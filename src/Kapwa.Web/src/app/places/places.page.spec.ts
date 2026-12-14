import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Router, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { routes } from '../app.routes';
import { dialogDrawn, findButton, typeInto } from '../testing/dialog';
import { pendingRequest } from '../testing/http';

describe('PlacesPage', () => {
  let http: HttpTestingController;
  let root: HTMLElement;
  let harness: RouterTestingHarness;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter(routes)],
    }).compileComponents();
    http = TestBed.inject(HttpTestingController);
    harness = await RouterTestingHarness.create();
    const navigation = harness.navigateByUrl('/places');
    await vi.waitFor(() => http.expectOne('/api/auth/me').flush({ userId: 'u1', userName: 'owner', role: 'editor' }));
    await navigation;
    root = harness.routeNativeElement as HTMLElement;
  });

  afterEach(() => {
    document.body.querySelectorAll('.cdk-overlay-container').forEach((c) => (c.innerHTML = ''));
  });

  const hit = (id: string, name: string) => ({
    id,
    sex: null,
    livingStatus: null,
    parentPlaceId: null,
    untrusted: { nameAsWritten: name, writtenAs: null, writtenInSourceTitle: null },
  });

  it('lists the places added last before any search', async () => {
    (await pendingRequest(http, '/api/places?limit=50')).flush({ kind: 'place', truncated: true, results: [hit('x1', 'Jandig')] });
    harness.detectChanges();
    expect(root.textContent).toContain('Added last');
    const link = root.querySelector('.places tbody a');
    expect(link?.textContent?.trim()).toBe('Jandig');
    expect(link?.getAttribute('href')).toBe('/places/x1');
    expect(root.textContent).toContain('There are more places than shown. Search to find the others.');
  });

  it('says when the tree has no places', async () => {
    (await pendingRequest(http, '/api/places?limit=50')).flush({ kind: 'place', truncated: false, results: [] });
    harness.detectChanges();
    expect(root.textContent).toContain('No places yet.');
  });

  it('says when the places added last could not be loaded', async () => {
    (await pendingRequest(http, '/api/places?limit=50')).flush(null, { status: 500, statusText: 'Server Error' });
    harness.detectChanges();
    expect(root.textContent).toContain('Could not load the places. Try again.');
  });

  it('lists the places a search finds', async () => {
    typeInto('#places-search', 'jan');
    findButton(root, 'Search')!.click();
    (await pendingRequest(http, '/api/search?q=jan&kind=place')).flush({ kind: 'place', truncated: false, results: [hit('pl3', 'Jandig')] });
    harness.detectChanges();
    const links = Array.from(root.querySelectorAll('a')).filter((a) => a.getAttribute('href') === '/places/pl3');
    expect(links.map((a) => a.textContent!.trim())).toEqual(['Jandig']);
  });

  it('notes the other name a searched place was found by', async () => {
    typeInto('#places-search', 'mala');
    findButton(root, 'Search')!.click();
    (await pendingRequest(http, '/api/search?q=mala&kind=place')).flush({
      kind: 'place',
      truncated: false,
      results: [{ ...hit('pl4', 'Maribojoc'), untrusted: { nameAsWritten: 'Maribojoc', writtenAs: 'Malabojoc', writtenInSourceTitle: null } }, hit('pl5', 'Malabon')],
    });
    harness.detectChanges();
    const rows = Array.from(root.querySelectorAll('.places tbody tr')).map((r) => (r.textContent ?? '').replace(/\s+/g, ' ').trim());
    expect(rows[0]).toContain('also written Malabojoc');
    expect(rows[1]).not.toContain('also written');
  });

  it('says when no place matches', async () => {
    typeInto('#places-search', 'zzz');
    findButton(root, 'Search')!.click();
    (await pendingRequest(http, '/api/search?q=zzz&kind=place')).flush({ kind: 'place', truncated: false, results: [] });
    harness.detectChanges();
    expect(root.textContent).toContain('No places match.');
  });

  it('creates a place and opens its page', async () => {
    findButton(root, 'New place')!.click();
    await dialogDrawn('app-place-dialog');
    expect(document.body.querySelector<HTMLInputElement>('#place-name')!.value).toBe('');
    typeInto('#place-name', 'Loon');
    document.body.querySelector<HTMLButtonElement>('app-place-dialog button[type="submit"]')!.click();
    const post = http.expectOne('/api/places');
    expect(post.request.method).toBe('POST');
    expect(post.request.body).toEqual({ name: 'Loon', parentPlaceId: null, alternativeNames: [] });
    post.flush({ id: 'pl7' });
    await vi.waitFor(() => http.expectOne('/api/auth/me').flush({ userId: 'u1', userName: 'owner', role: 'editor' }));
    await vi.waitFor(() => expect(TestBed.inject(Router).url).toBe('/places/pl7'));
    await vi.waitFor(() => http.expectOne('/api/places/pl7'));
  });

  it('sends nothing while the name is blank', async () => {
    findButton(root, 'New place')!.click();
    await dialogDrawn('app-place-dialog');
    document.body.querySelector<HTMLButtonElement>('app-place-dialog button[type="submit"]')!.click();
    http.expectNone('/api/places');
    TestBed.tick();
    expect(document.body.querySelector('app-place-dialog')!.textContent).toContain('Enter a name.');
  });
});
