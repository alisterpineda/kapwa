import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { SearchPage } from './search.page';
import { CitationListItem, CitationListResult, SearchResult } from '../core/models';
import { vi } from 'vitest';
import { clearOverlays, dialogDrawn, findButton } from '../testing/dialog';
import { signInAs } from '../testing/session';
import { pendingRequest } from '../testing/http';

function hit(id: string, name: string, sex = 'male'): SearchResult['results'][number] {
  return {
    id,
    sex,
    lifeStatus: null,
    parentPlaceId: null,
    untrusted: { nameAsWritten: name, writtenAs: null, writtenInSourceTitle: null },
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
): CitationListItem {
  return {
    citationId,
    sourceId: 's1',
    isPrivate: false,
    createdAt: '2026-12-01T00:00:00Z',
    date: null,
    personIds: [],
    untrusted: { sourceTitle, locator: null, names, ...overrides },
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
    signInAs('editor');
  });

  /** Answers the start page's citations request. */
  async function answerCitations(body: CitationListResult = citations()): Promise<void> {
    await vi.waitFor(() => {
      const open = http.match('/api/citations?limit=10').filter((request) => !request.cancelled);
      expect(open.length).toBe(1);
      open[0].flush(body);
    });
  }

  async function settle(harness: RouterTestingHarness): Promise<HTMLElement> {
    await harness.fixture.whenStable();
    harness.detectChanges();
    return harness.routeNativeElement as HTMLElement;
  }

  it('shows a failure as an alert', async () => {
    const harness = await RouterTestingHarness.create('/');
    (await pendingRequest(http, '/api/persons?limit=10')).flush(null, {
      status: 500,
      statusText: 'Server Error',
    });
    const page = await settle(harness);

    expect(page.querySelector('h1')?.textContent?.trim()).toBe('Kapwa');
    const alert = page.querySelector('[hlmAlert][role="alert"]');
    expect(alert?.textContent).toContain('Could not load what was added last.');
    expect(findButton(page, 'Try again')).toBeDefined();
  });

  it('loads what was added last when Try again is pressed after a failure', async () => {
    const harness = await RouterTestingHarness.create('/');
    (await pendingRequest(http, '/api/persons?limit=10')).flush(null, { status: 500, statusText: 'Server Error' });
    const page = await settle(harness);
    // The citations request of the failed load is dropped with it.
    http.match('/api/citations?limit=10');

    findButton(page, 'Try again')!.click();
    await settle(harness);
    expect(page.querySelector('[role="alert"]')).toBeNull();

    (await pendingRequest(http, '/api/persons?limit=10')).flush(result({ results: [hit('p1', 'Juan Alagon')] }));
    await answerCitations();
    await settle(harness);
    expect(page.querySelector('.persons')?.textContent).toContain('Juan Alagon');
  });

  it('lists what was added last even when the address names a search', async () => {
    const harness = await RouterTestingHarness.create('/?q=jose');
    (await pendingRequest(http, '/api/persons?limit=10')).flush(
      result({ results: [hit('p1', 'Juan Alagon')] }),
    );
    await answerCitations(citations([citation('c1', 'Libro de bautismos')]));
    const page = await settle(harness);
    http.expectNone((request) => request.url.includes('/search'));

    expect(page.querySelector('.persons [hlmCardTitle]')?.textContent).toBe('Recent people');
    expect(page.querySelector('.citations [hlmCardTitle]')?.textContent).toBe('Recent citations');
    expect(
      Array.from(page.querySelectorAll('h1, h2')).some((heading) =>
        heading.textContent?.includes('Results for'),
      ),
    ).toBe(false);
  });

  it('lists the citations and persons added last when there is no search', async () => {
    const harness = await RouterTestingHarness.create('/');
    (await pendingRequest(http, '/api/persons?limit=10')).flush(
      result({ results: [hit('p1', 'Juan Alagon')], truncated: true }),
    );
    await answerCitations(citations([citation('c1', 'Libro de bautismos', ['Juan Alagon'])], true));
    const page = await settle(harness);
    http.expectNone((request) => request.url.includes('/search'));

    expect(page.querySelector('h1')?.textContent?.trim()).toBe('Kapwa');
    expect(page.querySelector('.persons [hlmCardTitle]')?.textContent).toBe('Recent people');
    expect(page.querySelector('.persons a[href="/persons/p1"]')?.textContent).toContain(
      'Juan Alagon',
    );
    expect(page.querySelector('.citations [hlmCardTitle]')?.textContent).toBe('Recent citations');
    expect(page.querySelector('.citations a[href="/citations/c1"]')?.textContent).toContain(
      'Libro de bautismos',
    );
    expect(findButton(page.querySelector('.persons')!, 'New person')).toBeDefined();
    expect(page.querySelector('.citations a[href="/citations/new"]')).not.toBeNull();
    // More than fit is not something to narrow on the start page.
    expect(page.textContent).not.toContain('Narrow the search');
  });

  it('says how to start when the tree is empty', async () => {
    const harness = await RouterTestingHarness.create('/');
    (await pendingRequest(http, '/api/persons?limit=10')).flush(result());
    await answerCitations();
    const page = await settle(harness);

    const start = page.querySelector('.start-here')!;
    expect(start.textContent).toContain('Nothing here yet');
    expect(start.textContent).toContain(
      'Start with a citation, such as a baptism or a marriage in a register, and add the people it names.',
    );
    expect(start.textContent).toContain('New citation');
    expect(Array.from(start.querySelectorAll('a')).map((a) => a.getAttribute('href'))).toEqual([
      '/citations/new',
    ]);
    findButton(start, 'New person')!.click();
    await dialogDrawn('app-new-person-dialog');
    clearOverlays();
    expect(page.querySelector('.persons')).toBeNull();
  });
});
