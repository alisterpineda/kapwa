import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { SearchPage } from './search.page';
import { SearchResult } from '../core/models';
import { SearchResubmit } from './search-box';
import { pendingRequest } from '../testing/http';

function hit(
  id: string,
  name: string,
  sex = 'male',
  writtenAs: string | null = null,
  writtenInSourceTitle: string | null = null,
): SearchResult['results'][number] {
  return {
    id,
    sex,
    livingStatus: 'deceased',
    parentPlaceId: null,
    untrusted: { nameAsWritten: name, writtenAs, writtenInSourceTitle },
  };
}

function result(overrides: Partial<SearchResult> = {}): SearchResult {
  return { kind: 'person', results: [], truncated: false, ...overrides };
}

describe('SearchPage', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([{ path: 'trees/:treeId', component: SearchPage }]),
      ],
    });
    http = TestBed.inject(HttpTestingController);
  });

  async function settle(harness: RouterTestingHarness): Promise<HTMLElement> {
    await harness.fixture.whenStable();
    harness.detectChanges();
    return harness.routeNativeElement as HTMLElement;
  }

  it('searches for the text in the URL and links each hit to its person page', async () => {
    const harness = await RouterTestingHarness.create('/trees/t1?q=alag');
    (await pendingRequest(http, '/api/trees/t1/search?q=alag')).flush(
      result({ results: [hit('p1', 'Juan Alagon'), hit('p2', 'Maria Alagón', 'female')] }),
    );
    const page = await settle(harness);

    expect(page.querySelector('h1')?.classList.contains('text-2xl')).toBe(true);
    expect(page.querySelector('ul li')!.textContent!.replace(/\s+/g, ' ')).toContain('Juan Alagon Male');
    const links = Array.from(page.querySelectorAll('ul a'));
    expect(links.map((a) => a.getAttribute('href'))).toEqual([
      '/trees/t1/persons/p1',
      '/trees/t1/persons/p2',
    ]);
    expect(links[0].textContent).toContain('Juan Alagon');
    expect(page.textContent).toContain('Female');
  });

  it('says when nothing matches and when there are more matches', async () => {
    const harness = await RouterTestingHarness.create('/trees/t1?q=zzz');
    (await pendingRequest(http, '/api/trees/t1/search?q=zzz')).flush(result());
    expect((await settle(harness)).textContent).toContain('No persons match.');

    await harness.navigateByUrl('/trees/t1?q=a');
    (await pendingRequest(http, '/api/trees/t1/search?q=a')).flush(
      result({ results: [hit('p1', 'Ana')], truncated: true }),
    );
    expect((await settle(harness)).textContent).toContain('More matches than shown. Narrow the search.');
  });

  it('shows the server message when the query is refused', async () => {
    const harness = await RouterTestingHarness.create('/trees/t1?q=%20');
    (await pendingRequest(http, '/api/trees/t1/search?q=%20')).flush(
      { code: 'invalid_query', message: 'Give a name to search for.' },
      { status: 400, statusText: 'Bad Request' },
    );
    expect((await settle(harness)).textContent).toContain('Give a name to search for.');
  });

  it('searches again when the same text is submitted after a failure', async () => {
    const harness = await RouterTestingHarness.create('/trees/t1?q=jose');
    (await pendingRequest(http, '/api/trees/t1/search?q=jose')).flush(null, { status: 500, statusText: 'Server Error' });
    const page = await settle(harness);
    expect(page.textContent).toContain('The search failed. Try again.');

    TestBed.inject(SearchResubmit).next();
    (await pendingRequest(http, '/api/trees/t1/search?q=jose')).flush(result({ results: [hit('p1', 'José')] }));

    expect((await settle(harness)).querySelector('ul a')?.textContent).toContain('José');
  });

  it('says which record spelling a hit was found by', async () => {
    const harness = await RouterTestingHarness.create('/trees/t1?q=molinsa');
    (await pendingRequest(http, '/api/trees/t1/search?q=molinsa')).flush(
      result({
        results: [
          hit('p1', 'Tomasa Molina', 'female', 'Tomasa Molinsa', 'Libro de casamientos'),
          hit('p2', 'Pedro Molinsa'),
        ],
      }),
    );
    const page = await settle(harness);

    const written = page.querySelectorAll('.written-as');
    expect(written.length).toBe(1);
    expect(written[0].textContent).toContain('written "Tomasa Molinsa" in Libro de casamientos');
    expect(page.querySelectorAll('li')[0].contains(written[0])).toBe(true);
  });

  it('shows a failure as an alert', async () => {
    const harness = await RouterTestingHarness.create('/trees/t1?q=jose');
    (await pendingRequest(http, '/api/trees/t1/search?q=jose')).flush(null, { status: 500, statusText: 'Server Error' });
    const alert = (await settle(harness)).querySelector('[hlmAlert][role="alert"]');
    expect(alert?.textContent).toContain('The search failed. Try again.');
  });

  it('says no such tree when the tree is missing', async () => {
    const harness = await RouterTestingHarness.create('/trees/t1?q=jose');
    (await pendingRequest(http, '/api/trees/t1/search?q=jose')).flush(
      { code: 'tree_not_found', message: 'ignored' },
      { status: 404, statusText: 'Not Found' },
    );
    const text = (await settle(harness)).textContent;

    expect(text).toContain('No such tree.');
    expect(text).not.toContain('The search failed. Try again.');
  });

  it('makes no request without a query', async () => {
    const harness = await RouterTestingHarness.create('/trees/t1');
    await settle(harness);
    http.expectNone((request) => request.url.includes('/search'));
  });
});
