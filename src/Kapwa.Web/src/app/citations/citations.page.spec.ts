import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { routes } from '../app.routes';
import { findButton, typeInto } from '../testing/dialog';
import { pendingRequest } from '../testing/http';

describe('CitationsPage', () => {
  let http: HttpTestingController;
  let root: HTMLElement;
  let harness: RouterTestingHarness;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter(routes)],
    }).compileComponents();
    http = TestBed.inject(HttpTestingController);
    harness = await RouterTestingHarness.create();
    const navigation = harness.navigateByUrl('/citations');
    await vi.waitFor(() => http.expectOne('/api/auth/me').flush({ userId: 'u1', userName: 'owner' }));
    await navigation;
    root = harness.routeNativeElement as HTMLElement;
  });

  const citation = (citationId: string, sourceTitle: string, names: string[] = []) => ({
    citationId,
    sourceId: 's1',
    folioSide: null,
    createdAt: '2026-12-01T00:00:00Z',
    untrusted: { sourceTitle, book: null, folio: null, entryNumber: null, film: null, imageNumber: null, names, locator: 'f. 88, no. 45' },
  });

  const titles = () => Array.from(root.querySelectorAll('.citations a')).map((a) => a.textContent!.trim());

  async function answerRecent(body: object): Promise<void> {
    (await pendingRequest(http, '/api/citations?limit=50')).flush(body);
    harness.detectChanges();
  }

  it('lists the citations added last, and leads to a new one', async () => {
    await answerRecent({ truncated: true, results: [citation('c1', 'Maribojoc baptisms', ['Juan Alagon', 'Aleja Ramasola'])] });
    expect(titles()).toEqual(['Maribojoc baptisms']);
    expect(root.querySelector('.citations a')?.getAttribute('href')).toBe('/citations/c1');
    expect(Array.from(root.querySelectorAll('.citations th')).map((th) => th.textContent!.trim())).toEqual(['Source', 'Where', 'Names']);
    expect(Array.from(root.querySelectorAll('.citations tbody td')).map((td) => td.textContent!.trim())).toEqual([
      'Maribojoc baptisms',
      'f. 88, no. 45',
      'Juan Alagon, Aleja Ramasola',
    ]);
    expect(root.textContent).toContain('There are more citations than shown. Search to find the others.');
    const add = Array.from(root.querySelectorAll('a')).find((a) => a.textContent?.trim() === 'New citation');
    expect(add?.getAttribute('href')).toBe('/citations/new');
  });

  it('says when the tree has no citations', async () => {
    await answerRecent({ truncated: false, results: [] });
    expect(root.textContent).toContain('No citations yet.');
  });

  it('lists the citations a search finds, and the ones added last again when the text is cleared', async () => {
    await answerRecent({ truncated: false, results: [citation('c1', 'Maribojoc baptisms')] });
    typeInto('#citations-search', ' loon ');
    findButton(root, 'Search')!.click();
    (await pendingRequest(http, '/api/citations?q=loon&limit=50')).flush({ truncated: true, results: [citation('c2', 'Loon marriages')] });
    harness.detectChanges();
    expect(titles()).toEqual(['Loon marriages']);
    expect(root.textContent).toContain('More citations than shown. Narrow the search.');
    expect(root.textContent).not.toContain('Added last');

    typeInto('#citations-search', '');
    findButton(root, 'Search')!.click();
    await answerRecent({ truncated: false, results: [citation('c1', 'Maribojoc baptisms')] });
    expect(titles()).toEqual(['Maribojoc baptisms']);
  });

  it('says when no citation matches', async () => {
    await answerRecent({ truncated: false, results: [citation('c1', 'Maribojoc baptisms')] });
    typeInto('#citations-search', 'zzz');
    findButton(root, 'Search')!.click();
    (await pendingRequest(http, '/api/citations?q=zzz&limit=50')).flush({ truncated: false, results: [] });
    harness.detectChanges();
    expect(root.textContent).toContain('No citations match.');
  });

  it('shows no earlier list when a search fails', async () => {
    await answerRecent({ truncated: false, results: [citation('c1', 'Maribojoc baptisms')] });
    typeInto('#citations-search', 'loon');
    findButton(root, 'Search')!.click();
    (await pendingRequest(http, '/api/citations?q=loon&limit=50')).flush(null, { status: 500, statusText: 'Server Error' });
    harness.detectChanges();
    expect(root.textContent).toContain('The search failed. Try again.');
    expect(titles()).toEqual([]);
  });
});
