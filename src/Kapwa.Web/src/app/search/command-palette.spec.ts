import '../testing/layout';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Component } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { formatDate } from '../core/dates';
import { SearchAllResult, SearchHit } from '../core/models';
import { SessionService } from '../core/session.service';
import { clearOverlays, dialogDrawn } from '../testing/dialog';
import { signInAs } from '../testing/session';
import { CommandPalette } from './command-palette';

@Component({ imports: [CommandPalette], template: '<app-command-palette />' })
class Host {}

@Component({ template: '' })
class Stub {}

const stubPaths = [
  'persons',
  'persons/:id',
  'citations',
  'citations/new',
  'citations/:id',
  'memos',
  'memos/:id',
  'places',
  'places/:id',
  'sources',
  'sources/:id',
  'repositories',
  'repositories/:id',
  'files',
];

const actionLabels = [
  'New person',
  'New citation',
  'New place',
  'New source',
  'New repository',
  'New memo',
  'Go to People',
  'Go to Citations',
  'Go to Memos',
  'Go to Issues',
  'Go to Places',
  'Go to Sources',
  'Go to Repositories',
  'Go to Files',
];

const newLabels = actionLabels.filter((label) => label.startsWith('New '));

describe('CommandPalette', () => {
  let fixture: ComponentFixture<Host>;

  beforeEach(async () => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter(stubPaths.map((path) => ({ path, component: Stub }))),
        provideHttpClient(),
        provideHttpClientTesting(),
      ],
    });
    signInAs('editor');
    fixture = TestBed.createComponent(Host);
    await fixture.whenStable();
  });

  const dialog = (): HTMLElement | null => document.querySelector('[role="dialog"]');
  const input = (): HTMLInputElement | null =>
    document.querySelector<HTMLInputElement>('[role="dialog"] input');
  const commandItems = (): HTMLElement[] =>
    Array.from(document.querySelectorAll<HTMLElement>('[role="dialog"] button[role="option"]'));
  const shown = (): string[] =>
    commandItems()
      .filter((b) => !b.hasAttribute('data-hidden'))
      .map((b) => b.textContent?.trim() ?? '');

  function press(init: KeyboardEventInit): void {
    document.dispatchEvent(
      new KeyboardEvent('keydown', { key: 'k', bubbles: true, cancelable: true, ...init }),
    );
  }

  async function opened(): Promise<void> {
    press({ metaKey: true });
    await vi.waitFor(() => expect(input()).not.toBeNull());
  }

  async function type(value: string): Promise<void> {
    input()!.value = value;
    input()!.dispatchEvent(new Event('input'));
    await fixture.whenStable();
  }

  it('lists the actions when nothing is typed', async () => {
    await opened();

    expect(shown()).toEqual(actionLabels);
    expect(document.querySelector('[data-slot="command-group-label"]')?.textContent?.trim()).toBe(
      'Actions',
    );
  });

  it('offers a viewer Issues and no new records, and a guest neither', async () => {
    signInAs('viewer');
    await opened();

    const lists = actionLabels.filter((label) => !label.startsWith('New '));
    expect(shown()).toEqual(lists);
    await type('new');
    expect(shown()).toEqual([]);

    await type('');
    signInAs('guest');
    await fixture.whenStable();
    expect(shown()).toEqual(lists.filter((label) => label !== 'Go to Issues'));
  });

  it('offers no list of memos or files to a guest who is given none', async () => {
    const http = TestBed.inject(HttpTestingController);
    const loaded = TestBed.inject(SessionService).load();
    http.expectOne('/api/auth/me').flush({ userId: 'u2', userName: 'vi', role: 'guest', sourceFiles: false, memos: false });
    await loaded;
    await opened();

    expect(shown()).toEqual(['Go to People', 'Go to Citations', 'Go to Places', 'Go to Sources', 'Go to Repositories']);
  });

  it('hides the actions the text does not name', async () => {
    await opened();

    await type('new');
    expect(shown()).toEqual(newLabels);

    await type('FILES');
    expect(shown()).toEqual(['Go to Files']);
  });

  it('opens the page of the action chosen and closes', async () => {
    await opened();

    commandItems()
      .find((b) => b.textContent?.includes('New citation'))!
      .click();

    await vi.waitFor(() => expect(TestBed.inject(Router).url).toBe('/citations/new'));
    await vi.waitFor(() => expect(commandItems()).toHaveLength(0));
    expect(dialog()).toBeNull();
  });

  it('closes and opens the dialog of a kind created in one', async () => {
    await opened();
    const before = TestBed.inject(Router).url;

    commandItems()
      .find((b) => b.textContent?.includes('New person'))!
      .click();

    await dialogDrawn('app-new-person-dialog');
    await vi.waitFor(() => expect(commandItems()).toHaveLength(0));
    expect(document.body.querySelector('app-new-person-dialog')).not.toBeNull();
    expect(TestBed.inject(Router).url).toBe(before);
    clearOverlays();
  });

  it('runs no action the text hides when Enter is pressed', async () => {
    await opened();
    const router = TestBed.inject(Router);
    const before = router.url;

    await type('juan');
    expect(shown()).toEqual([]);
    input()!.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', bubbles: true, cancelable: true }));
    await fixture.whenStable();

    expect(router.url).toBe(before);
    expect(input()).not.toBeNull();
  });

  it('opens and closes with Command K or Control K, empty each time', async () => {
    await opened();
    expect(shown()).toHaveLength(actionLabels.length);

    await type('new');
    expect(shown()).toEqual(newLabels);
    press({ metaKey: true });
    await vi.waitFor(() => expect(commandItems()).toHaveLength(0));

    press({ ctrlKey: true });
    await vi.waitFor(() => expect(input()).not.toBeNull());
    expect(input()!.value).toBe('');
    expect(shown()).toEqual(actionLabels);
  });

  describe('searching every kind', () => {
    let http: HttpTestingController;

    beforeEach(() => {
      http = TestBed.inject(HttpTestingController);
    });

    afterEach(() => {
      vi.useRealTimers();
    });

    const hit = (id: string, untrusted: Partial<SearchHit['untrusted']> = {}): SearchHit => ({
      id,
      sex: null,
      lifeStatus: null,
      parentPlaceId: null,
      untrusted: { nameAsWritten: null, writtenAs: null, writtenInSourceTitle: null, ...untrusted },
    });

    const answer = (found: Partial<SearchAllResult> = {}): SearchAllResult => {
      const none = (kind: string) => ({ kind, results: [], truncated: false });
      return {
        persons: none('person'),
        citations: { results: [], truncated: false },
        memos: none('memo'),
        places: none('place'),
        sources: none('source'),
        repositories: none('repository'),
        files: none('file'),
        ...found,
      };
    };

    const group = (kind: string, hits: SearchHit[]) => ({ kind, results: hits, truncated: false });

    const requests = (q: string) =>
      http.match((r) => r.url === '/api/search/all' && r.params.get('q') === q).filter((r) => !r.cancelled);

    /** Types the text without waiting for the app to be stable, which a pending timer would hold up. */
    async function typeNow(value: string): Promise<void> {
      input()!.value = value;
      input()!.dispatchEvent(new Event('input'));
      await settle();
    }

    /** Lets the app draw what has changed. */
    async function settle(): Promise<void> {
      await vi.advanceTimersByTimeAsync(0);
      fixture.detectChanges();
      await vi.advanceTimersByTimeAsync(0);
    }

    /** Types the text and lets the pause go by. */
    async function search(text: string): Promise<void> {
      await typeNow(text);
      await vi.advanceTimersByTimeAsync(300);
    }

    async function openedWithTimers(): Promise<void> {
      await opened();
      vi.useFakeTimers();
    }

    const lines = (row: HTMLElement): string[] =>
      Array.from(row.querySelectorAll('span span')).map((s) => s.textContent?.trim() ?? '');

    const row = (first: string): HTMLElement =>
      commandItems().find((b) => lines(b)[0] === first)!;

    it('asks nothing until two characters and a pause', async () => {
      await openedWithTimers();

      await typeNow(' r ');
      await vi.advanceTimersByTimeAsync(1000);
      http.expectNone((r) => r.url === '/api/search/all');

      await typeNow('re');
      await vi.advanceTimersByTimeAsync(299);
      http.expectNone((r) => r.url === '/api/search/all');

      await vi.advanceTimersByTimeAsync(1);
      const request = http.expectOne('/api/search/all?q=re&limit=5');
      request.flush(answer());
    });

    it('lists the groups that found something in a fixed order, above the actions', async () => {
      await openedWithTimers();

      await search('re');
      requests('re')[0].flush(
        answer({
          files: group('file', [hit('f1', { nameAsWritten: 'scan.pdf', sourceTitle: 'Register' })]),
          persons: group('person', [hit('p1', { nameAsWritten: 'Ana Reyes' })]),
          places: group('place', [hit('l1', { nameAsWritten: 'Regina' })]),
        }),
      );
      await settle();

      const labels = Array.from(
        document.querySelectorAll<HTMLElement>('[data-slot="command-group"]'),
      )
        .filter((g) => !g.hasAttribute('data-hidden'))
        .map((g) => g.querySelector('[data-slot="command-group-label"]')?.textContent?.trim());
      expect(labels).toEqual(['People', 'Places', 'Files', 'Actions']);
      expect(shown().at(-1)).toBe('Go to Repositories');
    });

    it("shows each kind's row as its own lines", async () => {
      await openedWithTimers();

      await search('re');
      const citation = (
        id: string,
        names: string[],
        sourceTitle: string,
        date: string | null,
      ) => ({
        citationId: id,
        sourceId: 's' + id,
        createdAt: '2026-01-01T00:00:00Z',
        date: date ? { normalized: date, sortDate: date, qualifier: 'exact', calendar: 'gregorian' } : null,
        personIds: [],
        untrusted: { sourceTitle, locator: null, names },
      });
      requests('re')[0].flush(
        answer({
          persons: group('person', [hit('p1')]),
          citations: {
            truncated: false,
            results: [
              citation('c1', ['José Alagón', 'Josefa Ramasola'], 'Bautismos', '1890-03-02'),
              citation('c2', [], 'Entierros', '1901-05-07'),
              citation('c3', ['Ana Reyes'], 'Padrón', null),
              citation('c4', [], 'Libro', null),
            ],
          },
          places: group('place', [hit('l1', { nameAsWritten: 'Jandig', parentNames: ['Maribojoc', 'Bohol'] })]),
          files: group('file', [hit('f1', { sourceTitle: 'Register' })]),
        }),
      );
      await settle();

      expect(lines(row('Unnamed person'))).toEqual(['Unnamed person']);
      expect(lines(row('José Alagón, Josefa Ramasola'))).toEqual([
        'José Alagón, Josefa Ramasola',
        `${formatDate('1890-03-02')} · Bautismos`,
      ]);
      expect(lines(row('Entierros'))).toEqual(['Entierros', formatDate('1901-05-07')]);
      expect(lines(row('Ana Reyes'))).toEqual(['Ana Reyes', 'Padrón']);
      expect(lines(row('Libro'))).toEqual(['Libro']);
      expect(lines(row('Jandig'))).toEqual(['Jandig', 'Maribojoc, Bohol']);
      expect(lines(row('Unnamed file'))).toEqual(['Unnamed file', 'Register']);
    });

    it('opens a chosen hit and closes', async () => {
      await openedWithTimers();
      await search(' regi ');
      requests('regi')[0].flush(
        answer({
          persons: group('person', [hit('p1', { nameAsWritten: 'Ana Reyes' })]),
          files: group('file', [hit('f1', { nameAsWritten: 'scan.pdf', sourceTitle: 'Register' })]),
        }),
      );
      await settle();

      row('scan.pdf').click();
      const router = TestBed.inject(Router);
      await vi.waitFor(() => expect(router.url).toBe('/files?q=regi&file=f1'));
      await vi.waitFor(() => expect(commandItems()).toHaveLength(0));

      await opened();
      await search('regi');
      requests('regi')[0].flush(
        answer({ persons: group('person', [hit('p1', { nameAsWritten: 'Ana Reyes' })]) }),
      );
      await settle();
      row('Ana Reyes').click();
      await vi.waitFor(() => expect(router.url).toBe('/persons/p1'));
      await vi.waitFor(() => expect(commandItems()).toHaveLength(0));
    });

    it('moves through the hits with the arrow keys, starting from the first', async () => {
      const active = (): string[] =>
        commandItems()
          .filter((b) => b.getAttribute('aria-selected') === 'true')
          .map((b) => lines(b)[0]);
      const pressArrow = async (key: 'ArrowDown' | 'ArrowUp', keyCode: number): Promise<void> => {
        input()!.dispatchEvent(new KeyboardEvent('keydown', { key, keyCode, bubbles: true, cancelable: true }));
        await settle();
      };
      await openedWithTimers();
      await search('reyes');
      requests('reyes')[0].flush(
        answer({
          persons: group('person', [hit('p1', { nameAsWritten: 'Ana Reyes' }), hit('p2', { nameAsWritten: 'Ben Reyes' })]),
          places: group('place', [hit('l1', { nameAsWritten: 'Reyes' })]),
        }),
      );
      await settle();
      expect(active()).toEqual(['Ana Reyes']);

      await pressArrow('ArrowDown', 40);
      expect(active()).toEqual(['Ben Reyes']);
      await pressArrow('ArrowDown', 40);
      expect(active()).toEqual(['Reyes']);
      await pressArrow('ArrowUp', 38);
      expect(active()).toEqual(['Ben Reyes']);
    });

    it('opens a memo found by its title', async () => {
      await openedWithTimers();
      await search('bapt');
      requests('bapt')[0].flush(
        answer({ memos: group('memo', [hit('n1', { nameAsWritten: 'Baptism search' })]) }),
      );
      await settle();

      row('Baptism search').click();
      await vi.waitFor(() => expect(TestBed.inject(Router).url).toBe('/memos/n1'));
      await vi.waitFor(() => expect(commandItems()).toHaveLength(0));
    });

    it('says when it is searching, when nothing matches and when the search failed', async () => {
      await openedWithTimers();
      const text = () => document.querySelector('[role="dialog"]')!.textContent;

      await search('re');
      expect(text()).toContain('Searching…');
      requests('re')[0].flush(answer());
      await settle();
      expect(text()).toContain('Nothing matches.');
      expect(text()).not.toContain('Searching…');

      await search('rex');
      requests('rex')[0].flush('boom', { status: 500, statusText: 'Server Error' });
      await settle();
      expect(text()).toContain('The search failed. Try again.');
      expect(text()).not.toContain('Nothing matches.');
    });

    it('never shows an answer for text it no longer holds', async () => {
      await openedWithTimers();

      await search('reg');
      const first = http.expectOne('/api/search/all?q=reg&limit=5');
      await typeNow('regi');
      expect(first.cancelled).toBe(true);
      await vi.advanceTimersByTimeAsync(300);
      requests('regi')[0].flush(
        answer({ persons: group('person', [hit('p2', { nameAsWritten: 'Regina Cruz' })]) }),
      );
      await settle();

      expect(shown()).toContain('Regina Cruz');
    });

    it('offers to view all of a truncated group in its list page', async () => {
      await openedWithTimers();

      await search(' maribojoc ');
      requests('maribojoc')[0].flush(
        answer({
          persons: group('person', [hit('p1', { nameAsWritten: 'Ana Maribojoc' })]),
          places: { ...group('place', [hit('l1', { nameAsWritten: 'Maribojoc' })]), truncated: true },
        }),
      );
      await settle();

      const viewAll = shown().filter((label) => label.startsWith('View all'));
      expect(viewAll).toEqual(['View all in Places']);
      commandItems()
        .find((b) => b.textContent?.trim() === 'View all in Places')!
        .click();
      const router = TestBed.inject(Router);
      await vi.waitFor(() => expect(router.url).toBe('/places?q=maribojoc'));
      await vi.waitFor(() => expect(commandItems()).toHaveLength(0));
    });
  });
});
