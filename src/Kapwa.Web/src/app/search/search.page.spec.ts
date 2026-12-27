import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, TestRequest, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter, Router } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { SearchPage } from './search.page';
import { CitationListItem, CitationListResult, SearchResult, SelfSuggestionView } from '../core/models';
import { SessionService } from '../core/session.service';
import { Toasts } from '../core/toasts';
import { vi } from 'vitest';
import { clearOverlays, dialogDrawn, findButton, noContent, textOf } from '../testing/dialog';
import { personHit } from '../testing/person-picker';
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

@Component({ template: '' })
class ElsewherePage {}

const clara: SelfSuggestionView = {
  total: 1,
  people: [personHit('p7', 'Clara Whitfield', { life: { birth: { sortDate: '1961-01-01', year: 1961 } as never, death: null } })],
};

describe('SearchPage', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([
          { path: '', pathMatch: 'full', component: SearchPage },
          { path: 'preferences', component: ElsewherePage },
          { path: 'persons/:id', component: ElsewherePage },
          { path: 'elsewhere', component: ElsewherePage },
        ]),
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

  /** Answers what the start page asks of a user who has chosen nobody: by default, that there is nothing to ask them. */
  async function answerPreferences(suggestion: SelfSuggestionView | null = null, asksOnHome = suggestion !== null): Promise<void> {
    (await pendingRequest(http, '/api/preferences')).flush({ self: { person: null, suggestion, asksOnHome } });
  }

  /** Opens the start page as a user who is asked who they are, with the lists answered. */
  async function openAsked(suggestion: SelfSuggestionView = clara) {
    const harness = await RouterTestingHarness.create('/');
    await answerPreferences(suggestion);
    (await pendingRequest(http, '/api/persons?limit=10')).flush(result({ results: [hit('p1', 'Juan Alagon')] }));
    await answerCitations();
    return { harness, page: await settle(harness) };
  }

  const card = (page: HTMLElement) => page.querySelector('app-self-card section');
  const cardTitle = (page: HTMLElement) => textOf(card(page)!.querySelector('h2')!);
  const me = (page: HTMLElement) => findButton(page, 'This is me');
  const close = (page: HTMLElement) => page.querySelector<HTMLButtonElement>('app-self-card button[aria-label="Close"]')!;
  const link = (page: HTMLElement, text: string) =>
    Array.from(card(page)!.querySelectorAll('a')).find((a) => textOf(a) === text)!.getAttribute('href');

  /** Answers a choice with the server's refusal of a person who has been deleted. */
  function refuse(choice: TestRequest): void {
    choice.flush({ code: 'person_not_found', message: 'That person is no longer in the tree.' }, { status: 404, statusText: 'Not Found' });
  }

  async function settle(harness: RouterTestingHarness): Promise<HTMLElement> {
    await harness.fixture.whenStable();
    harness.detectChanges();
    return harness.routeNativeElement as HTMLElement;
  }

  it('shows a failure as an alert', async () => {
    const harness = await RouterTestingHarness.create('/');
    await answerPreferences();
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
    await answerPreferences();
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
    await answerPreferences();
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
    await answerPreferences();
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
    await answerPreferences();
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

  it('asks who the user is and saves it at once', async () => {
    const { harness, page } = await openAsked();
    expect(cardTitle(page)).toBe('Is this you?');
    expect(textOf(card(page)!)).toContain('See how you\'re related to everyone in the tree.');
    expect(textOf(card(page)!)).toContain('born 1961');
    expect(Array.from(page.querySelectorAll('h1, h2')).map(textOf)).toEqual(['Kapwa', 'Is this you?', 'Recent people', 'Recent citations']);

    me(page)!.click();
    me(page)!.click();
    const request = await pendingRequest(http, '/api/preferences/self');
    expect(request.request.method).toBe('PUT');
    expect(request.request.body).toEqual({ personId: 'p7' });
    request.flush(null, noContent);
    await settle(harness);

    expect(cardTitle(page)).toBe("You're Clara Whitfield");
    expect(textOf(card(page)!)).toContain("Each person's page now says how they're related to you.");
    expect(me(page)).toBeUndefined();
    expect(link(page, 'Open your page')).toBe('/persons/p7');
    expect(link(page, 'Change')).toBe('/preferences');
    expect(TestBed.inject(SessionService).user()!.personId).toBe('p7');

    close(page).click();
    await settle(harness);
    expect(card(page)).toBeNull();
    http.expectNone('/api/preferences/self/close-home-card');
  });

  it('closes for good', async () => {
    const { harness, page } = await openAsked();

    close(page).click();
    await settle(harness).then(() => expect(card(page)).toBeNull());
    const request = await pendingRequest(http, '/api/preferences/self/close-home-card');
    expect(request.request.method).toBe('POST');
    expect(request.request.body).toBeNull();
    request.flush(null, noContent);
    await settle(harness);
    expect(card(page)).toBeNull();
    expect(page.querySelector('.persons')?.textContent).toContain('Juan Alagon');
  });

  it('says when it could not be closed for good', async () => {
    const shown = vi.spyOn(TestBed.inject(Toasts), 'error').mockImplementation(() => undefined);
    const { harness, page } = await openAsked();

    close(page).click();
    (await pendingRequest(http, '/api/preferences/self/close-home-card')).flush(null, { status: 500, statusText: 'Server Error' });
    await settle(harness);
    expect(shown).toHaveBeenCalledWith('Could not close this for good');
    expect(card(page)).toBeNull();
  });

  it('leads to Preferences when many people match', async () => {
    const { harness, page } = await openAsked({ total: 6, people: clara.people });
    expect(cardTitle(page)).toBe('6 people in the tree could be you');
    expect(me(page)).toBeUndefined();

    findButton(page, 'Show them')!.click();
    await harness.fixture.whenStable();
    expect(TestBed.inject(Router).url).toBe('/preferences?show=matches');
  });

  it('says why a choice was refused', async () => {
    const shown = vi.spyOn(TestBed.inject(Toasts), 'error').mockImplementation(() => undefined);
    const { harness, page } = await openAsked();

    me(page)!.click();
    refuse(await pendingRequest(http, '/api/preferences/self'));
    await settle(harness);

    expect(card(page)!.querySelector('[role="alert"]')?.textContent?.trim()).toBe('That person is no longer in the tree.');
    expect(cardTitle(page)).toBe('Is this you?');
    expect(me(page)).toBeDefined();
    expect(TestBed.inject(SessionService).user()!.personId).toBeUndefined();
    expect(shown).not.toHaveBeenCalled();
  });

  it('says in a toast why a choice was refused after the card was closed', async () => {
    const shown = vi.spyOn(TestBed.inject(Toasts), 'error').mockImplementation(() => undefined);
    const { harness, page } = await openAsked();

    me(page)!.click();
    const choice = await pendingRequest(http, '/api/preferences/self');
    close(page).click();
    (await pendingRequest(http, '/api/preferences/self/close-home-card')).flush(null, noContent);
    refuse(choice);
    await settle(harness);

    expect(shown).toHaveBeenCalledExactlyOnceWith('Could not save who you are', 'That person is no longer in the tree.');
    expect(card(page)).toBeNull();
  });

  it('says in a toast why a choice was refused after the page was left', async () => {
    const shown = vi.spyOn(TestBed.inject(Toasts), 'error').mockImplementation(() => undefined);
    const { harness, page } = await openAsked();

    me(page)!.click();
    const choice = await pendingRequest(http, '/api/preferences/self');
    await harness.navigateByUrl('/elsewhere');
    refuse(choice);

    expect(shown).toHaveBeenCalledExactlyOnceWith('Could not save who you are', 'That person is no longer in the tree.');
  });

  it('keeps the card when the lists fail and are tried again', async () => {
    const harness = await RouterTestingHarness.create('/');
    const preferences = await pendingRequest(http, '/api/preferences');
    (await pendingRequest(http, '/api/persons?limit=10')).flush(null, { status: 500, statusText: 'Server Error' });
    http.match('/api/citations?limit=10');
    preferences.flush({ self: { person: null, suggestion: clara, asksOnHome: true } });
    const page = await settle(harness);
    expect(cardTitle(page)).toBe('Is this you?');
    const drawn = card(page);

    findButton(page, 'Try again')!.click();
    (await pendingRequest(http, '/api/persons?limit=10')).flush(result({ results: [hit('p1', 'Juan Alagon')] }));
    await answerCitations();
    await settle(harness);

    expect(page.querySelector('.persons')).not.toBeNull();
    expect(card(page)).toBe(drawn);
    http.expectNone('/api/preferences');
  });

  it('asks nothing of someone it need not ask', async () => {
    const session = TestBed.inject(SessionService);
    const harness = await RouterTestingHarness.create('/elsewhere');

    async function visit(answer?: () => Promise<void>): Promise<void> {
      await harness.navigateByUrl('/preferences');
      await harness.navigateByUrl('/');
      await answer?.();
      (await pendingRequest(http, '/api/persons?limit=10')).flush(result({ results: [hit('p1', 'Juan Alagon')] }));
      await answerCitations();
      const page = await settle(harness);
      expect(page.querySelector('.persons')).not.toBeNull();
      expect(card(page)).toBeNull();
      expect(page.querySelector('[role="alert"]')).toBeNull();
    }

    await visit(() => answerPreferences(clara, false));
    await visit(async () =>
      (await pendingRequest(http, '/api/preferences')).flush(null, { status: 500, statusText: 'Server Error' }),
    );
    signInAs('editor', 'p7');
    await visit();
    http.expectNone('/api/preferences');
    session.user.set({ userId: null, userName: null, role: 'viewer' });
    await visit();
    http.expectNone('/api/preferences');
  });
});
