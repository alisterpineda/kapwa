import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { SearchPage } from './search.page';
import { CitationListItem, CitationListResult, SearchResult } from '../core/models';
import { SearchResubmit } from './search-box';
import { vi } from 'vitest';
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

function citation(
  citationId: string,
  sourceTitle: string,
  names: string[] = [],
  overrides: Partial<CitationListItem['untrusted']> = {},
  folioSide: string | null = null,
): CitationListItem {
  return {
    citationId,
    sourceId: 's1',
    folioSide,
    createdAt: '2026-12-01T00:00:00Z',
    untrusted: { sourceTitle, book: null, folio: null, entryNumber: null, film: null, imageNumber: null, names, ...overrides },
  };
}

function citations(results: CitationListItem[] = [], truncated = false): CitationListResult {
  return { results, truncated };
}

describe('SearchPage', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([{ path: '', pathMatch: 'full', component: SearchPage }]),
      ],
    });
    http = TestBed.inject(HttpTestingController);
  });

  /** Answers the citations half of a search, or of the start page when there is no text. A request a failed search dropped is left alone. */
  async function answerCitations(q: string | null, body: CitationListResult = citations()): Promise<void> {
    const url = q === null ? '/api/citations?limit=10' : `/api/citations?q=${q}&limit=20`;
    await vi.waitFor(() => {
      const open = http.match(url).filter((request) => !request.cancelled);
      expect(open.length).toBe(1);
      open[0].flush(body);
    });
  }

  async function settle(harness: RouterTestingHarness): Promise<HTMLElement> {
    await harness.fixture.whenStable();
    harness.detectChanges();
    return harness.routeNativeElement as HTMLElement;
  }

  it('searches for the text in the URL and links each hit to its person page', async () => {
    const harness = await RouterTestingHarness.create('/?q=alag');
    (await pendingRequest(http, '/api/search?q=alag')).flush(
      result({ results: [hit('p1', 'Juan Alagon'), hit('p2', 'Maria Alagón', 'female')] }),
    );
    await answerCitations('alag');
    const page = await settle(harness);

    expect(page.querySelector('h1')?.classList.contains('text-2xl')).toBe(true);
    expect(page.querySelector('ul li')!.textContent!.replace(/\s+/g, ' ')).toContain('Juan Alagon Male');
    const links = Array.from(page.querySelectorAll('ul a'));
    expect(links.map((a) => a.getAttribute('href'))).toEqual([
      '/persons/p1',
      '/persons/p2',
    ]);
    expect(links[0].textContent).toContain('Juan Alagon');
    expect(page.textContent).toContain('Female');
  });

  it('says when nothing matches and when there are more matches', async () => {
    const harness = await RouterTestingHarness.create('/?q=zzz');
    (await pendingRequest(http, '/api/search?q=zzz')).flush(result());
    await answerCitations('zzz');
    const none = (await settle(harness)).textContent;
    expect(none).toContain('No persons match.');
    expect(none).toContain('No citations match.');

    await harness.navigateByUrl('/?q=a');
    (await pendingRequest(http, '/api/search?q=a')).flush(
      result({ results: [hit('p1', 'Ana')], truncated: true }),
    );
    await answerCitations('a');
    expect((await settle(harness)).textContent).toContain('More matches than shown. Narrow the search.');
  });

  it('shows the server message when the query is refused', async () => {
    const harness = await RouterTestingHarness.create('/?q=%20');
    (await pendingRequest(http, '/api/search?q=%20')).flush(
      { code: 'invalid_query', message: 'Give a name to search for.' },
      { status: 400, statusText: 'Bad Request' },
    );
    expect((await settle(harness)).textContent).toContain('Give a name to search for.');
  });

  it('searches again when the same text is submitted after a failure', async () => {
    const harness = await RouterTestingHarness.create('/?q=jose');
    (await pendingRequest(http, '/api/search?q=jose')).flush(null, { status: 500, statusText: 'Server Error' });
    const page = await settle(harness);
    expect(page.textContent).toContain('The search failed. Try again.');

    TestBed.inject(SearchResubmit).next();
    (await pendingRequest(http, '/api/search?q=jose')).flush(result({ results: [hit('p1', 'José')] }));
    await answerCitations('jose');

    expect((await settle(harness)).querySelector('ul a')?.textContent).toContain('José');
  });

  it('says which record spelling a hit was found by', async () => {
    const harness = await RouterTestingHarness.create('/?q=molinsa');
    (await pendingRequest(http, '/api/search?q=molinsa')).flush(
      result({
        results: [
          hit('p1', 'Tomasa Molina', 'female', 'Tomasa Molinsa', 'Libro de casamientos'),
          hit('p2', 'Pedro Molinsa'),
        ],
      }),
    );
    await answerCitations('molinsa');
    const page = await settle(harness);

    const written = page.querySelectorAll('.written-as');
    expect(written.length).toBe(1);
    expect(written[0].textContent).toContain('written "Tomasa Molinsa" in Libro de casamientos');
    expect(page.querySelectorAll('li')[0].contains(written[0])).toBe(true);
  });

  it('shows a failure as an alert', async () => {
    const harness = await RouterTestingHarness.create('/?q=jose');
    (await pendingRequest(http, '/api/search?q=jose')).flush(null, { status: 500, statusText: 'Server Error' });
    const alert = (await settle(harness)).querySelector('[hlmAlert][role="alert"]');
    expect(alert?.textContent).toContain('The search failed. Try again.');
  });

  it('says the search failed when the server answers 404', async () => {
    const harness = await RouterTestingHarness.create('/?q=jose');
    (await pendingRequest(http, '/api/search?q=jose')).flush(
      { code: 'not_found' },
      { status: 404, statusText: 'Not Found' },
    );
    const text = (await settle(harness)).textContent;

    expect(text).toContain('The search failed. Try again.');
  });

  it('lists the citations a search finds, each with where it is in its source and the names it writes', async () => {
    const harness = await RouterTestingHarness.create('/?q=alag');
    (await pendingRequest(http, '/api/search?q=alag')).flush(result());
    await answerCitations(
      'alag',
      citations(
        [
          citation('c1', 'Libro de bautismos', ['Eleuterio Alagon', 'Agustin Alagon'], { entryNumber: '461', folio: '84', imageNumber: '113' }, 'recto'),
          citation('c2', 'Libro de casamientos'),
        ],
        true,
      ),
    );
    const page = await settle(harness);

    expect(page.querySelector('h1')?.textContent).toContain('Results for "alag"');
    const rows = Array.from(page.querySelectorAll('.citations li'));
    expect(rows.map((row) => row.querySelector('a')?.getAttribute('href'))).toEqual(['/citations/c1', '/citations/c2']);
    expect(rows[0].querySelector('a')?.textContent).toContain('Libro de bautismos');
    expect(rows[0].querySelector('.locator')?.textContent).toBe('folio 84 (recto) · entry 461 · image 113');
    expect(rows[0].querySelector('.names')?.textContent).toBe('Eleuterio Alagon, Agustin Alagon');
    expect(rows[1].querySelector('.locator')).toBeNull();
    expect(rows[1].querySelector('.names')).toBeNull();
    expect(page.querySelector('.citations')?.textContent).toContain('More citations than shown. Narrow the search.');
  });

  it('lists the citations and persons added last when there is no search', async () => {
    const harness = await RouterTestingHarness.create('/');
    (await pendingRequest(http, '/api/persons?limit=10')).flush(result({ results: [hit('p1', 'Juan Alagon')], truncated: true }));
    await answerCitations(null, citations([citation('c1', 'Libro de bautismos', ['Juan Alagon'])], true));
    const page = await settle(harness);
    http.expectNone((request) => request.url.includes('/search'));

    expect(page.querySelector('h1')?.textContent?.trim()).toBe('Kapwa');
    expect(page.querySelector('.persons [hlmCardTitle]')?.textContent).toBe('Recent persons');
    expect(page.querySelector('.persons a[href="/persons/p1"]')?.textContent).toContain('Juan Alagon');
    expect(page.querySelector('.citations [hlmCardTitle]')?.textContent).toBe('Recent citations');
    expect(page.querySelector('.citations a[href="/citations/c1"]')?.textContent).toContain('Libro de bautismos');
    expect(page.querySelector('.persons a[href="/persons/new"]')).not.toBeNull();
    expect(page.querySelector('.citations a[href="/citations/new"]')).not.toBeNull();
    // More than fit is not something to narrow on the start page.
    expect(page.textContent).not.toContain('Narrow the search');
  });

  it('says how to start when the tree is empty', async () => {
    const harness = await RouterTestingHarness.create('/');
    (await pendingRequest(http, '/api/persons?limit=10')).flush(result());
    await answerCitations(null);
    const page = await settle(harness);

    const start = page.querySelector('.start-here')!;
    expect(start.textContent).toContain('Nothing here yet');
    expect(start.textContent).toContain('Start with a citation, such as a baptism or a marriage in a register, and add the people it names.');
    expect(start.textContent).toContain('New citation');
    expect(Array.from(start.querySelectorAll('a')).map((a) => a.getAttribute('href'))).toEqual(['/citations/new', '/persons/new']);
    expect(page.querySelector('.persons')).toBeNull();
  });
});
