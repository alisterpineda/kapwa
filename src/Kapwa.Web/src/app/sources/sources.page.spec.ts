import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Router, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { routes } from '../app.routes';
import { dialogDrawn, findButton, typeInto } from '../testing/dialog';
import { answerRepositorySearch, pendingRequest } from '../testing/http';

describe('SourcesPage', () => {
  let http: HttpTestingController;
  let root: HTMLElement;
  let harness: RouterTestingHarness;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter(routes)],
    }).compileComponents();
    http = TestBed.inject(HttpTestingController);
    harness = await RouterTestingHarness.create();
    const navigation = harness.navigateByUrl('/sources');
    await vi.waitFor(() => http.expectOne('/api/auth/me').flush({ userId: 'u1', userName: 'owner', role: 'editor' }));
    await navigation;
    root = harness.routeNativeElement as HTMLElement;
  });

  afterEach(() => {
    document.body.querySelectorAll('.cdk-overlay-container').forEach((c) => (c.innerHTML = ''));
  });

  const hit = (id: string, title: string) => ({
    id,
    sex: null,
    livingStatus: null,
    parentPlaceId: null,
    untrusted: { nameAsWritten: title, writtenAs: null, writtenInSourceTitle: null },
  });

  const sourceLinks = () =>
    Array.from(root.querySelectorAll('a')).filter((a) => a.getAttribute('href') === '/sources/s1');

  it('lists the sources added last before any search', async () => {
    (await pendingRequest(http, '/api/sources?limit=50')).flush({ kind: 'source', truncated: true, results: [hit('x1', 'Maribojoc baptisms')] });
    harness.detectChanges();
    expect(root.textContent).toContain('Added last');
    const link = root.querySelector('.sources tbody a');
    expect(link?.textContent?.trim()).toBe('Maribojoc baptisms');
    expect(link?.getAttribute('href')).toBe('/sources/x1');
    expect(root.textContent).toContain('There are more sources than shown. Search to find the others.');
  });

  it('says when the tree has no sources', async () => {
    (await pendingRequest(http, '/api/sources?limit=50')).flush({ kind: 'source', truncated: false, results: [] });
    harness.detectChanges();
    expect(root.textContent).toContain('No sources yet.');
  });

  it('says when the sources added last could not be loaded', async () => {
    (await pendingRequest(http, '/api/sources?limit=50')).flush(null, { status: 500, statusText: 'Server Error' });
    harness.detectChanges();
    expect(root.textContent).toContain('Could not load the sources. Try again.');
  });

  it('lists the sources a search finds', async () => {
    typeInto('#sources-search', 'marib');
    findButton(root, 'Search')!.click();
    (await pendingRequest(http, '/api/search?q=marib&kind=source')).flush({
      kind: 'source',
      truncated: false,
      results: [hit('s1', 'Maribojoc baptisms')],
    });
    harness.detectChanges();
    expect(sourceLinks().map((a) => a.textContent!.trim())).toEqual(['Maribojoc baptisms']);
  });

  it('says when no source matches', async () => {
    typeInto('#sources-search', 'zzz');
    findButton(root, 'Search')!.click();
    (await pendingRequest(http, '/api/search?q=zzz&kind=source')).flush({ kind: 'source', truncated: false, results: [] });
    harness.detectChanges();
    expect(root.textContent).toContain('No sources match.');
  });

  it('shows no earlier matches when a later search fails', async () => {
    typeInto('#sources-search', 'marib');
    findButton(root, 'Search')!.click();
    (await pendingRequest(http, '/api/search?q=marib&kind=source')).flush({
      kind: 'source',
      truncated: true,
      results: [hit('s1', 'Maribojoc baptisms')],
    });
    harness.detectChanges();
    typeInto('#sources-search', 'loon');
    findButton(root, 'Search')!.click();
    (await pendingRequest(http, '/api/search?q=loon&kind=source')).flush(null, { status: 500, statusText: 'Server Error' });
    harness.detectChanges();
    expect(root.textContent).toContain('The search failed. Try again.');
    expect(sourceLinks()).toEqual([]);
    expect(root.textContent).not.toContain('More matches than shown.');
  });

  it('says when there are more matches than shown', async () => {
    typeInto('#sources-search', 'marib');
    findButton(root, 'Search')!.click();
    (await pendingRequest(http, '/api/search?q=marib&kind=source')).flush({
      kind: 'source',
      truncated: true,
      results: [hit('s1', 'Maribojoc baptisms')],
    });
    harness.detectChanges();
    expect(sourceLinks().map((a) => a.textContent!.trim())).toEqual(['Maribojoc baptisms']);
    expect(root.textContent).toContain('More matches than shown. Narrow the search.');
  });

  it('creates a source with a holding and opens its page', async () => {
    findButton(root, 'New source')!.click();
    await dialogDrawn('app-source-dialog');
    const dialog = document.body.querySelector('app-source-dialog')!;
    expect(dialog.querySelector('h2')!.textContent!.trim()).toBe('New source');
    expect(document.body.querySelector<HTMLInputElement>('#source-title')!.value).toBe('');
    expect(dialog.querySelectorAll('input[role="combobox"]').length).toBe(0);
    typeInto('#source-title', 'Maribojoc baptisms');
    typeInto('#source-notes', 'Bound volume');
    findButton(dialog, 'Add repository')!.click();
    TestBed.tick();
    const box = dialog.querySelector<HTMLInputElement>('input[role="combobox"]')!;
    box.value = 'Parish archive';
    box.dispatchEvent(new Event('input'));
    TestBed.tick();
    await answerRepositorySearch(http, 'Parish archive', []);
    TestBed.tick();
    const options = dialog.querySelectorAll<HTMLElement>('[role="option"]');
    options[options.length - 1].click();
    TestBed.tick();
    dialog.querySelector<HTMLButtonElement>('button[type="submit"]')!.click();
    const post = http.expectOne('/api/sources');
    expect(post.request.method).toBe('POST');
    expect(post.request.body).toEqual({
      title: 'Maribojoc baptisms',
      notes: 'Bound volume',
      dateAsWritten: null,
      date: null,
      holdings: [{ repositoryName: 'Parish archive', note: null, url: null }],
    });
    post.flush({ id: 's9' });
    await vi.waitFor(() => http.expectOne('/api/auth/me').flush({ userId: 'u1', userName: 'owner', role: 'editor' }));
    await vi.waitFor(() => expect(TestBed.inject(Router).url).toBe('/sources/s9'));
    await vi.waitFor(() => http.expectOne('/api/sources/s9'));
  });

  it('a new source needs a title', async () => {
    findButton(root, 'New source')!.click();
    await dialogDrawn('app-source-dialog');
    document.body.querySelector<HTMLButtonElement>('app-source-dialog button[type="submit"]')!.click();
    http.expectNone('/api/sources');
    TestBed.tick();
    expect(document.body.querySelector('app-source-dialog')!.textContent).toContain('Enter a title.');
  });
});
