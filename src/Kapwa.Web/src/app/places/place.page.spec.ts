import '../testing/layout';
import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, TestRequest, provideHttpClientTesting } from '@angular/common/http/testing';
import { Router, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { PlacePage } from './place.page';
import { CitationLinkView, FactView, PlacePageView, PlaceFactsResult, IssueView } from '../core/models';
import {
  answerDiscardQuestion,
  cancelDialog,
  confirmDialog,
  dialogDrawn,
  dialogGone,
  findButton,
  hostConfirmations,
  menuItem,
  noContent,
  openRowMenu,
  typeInto,
} from '../testing/dialog';
import { answerRecordIssues, expectRecordIssues, issueView, namingPeople } from '../testing/issue';
import { expectKeptRecordPage, passOverKeptRecords } from '../testing/kept-records';
import { signInAs } from '../testing/session';
import { KeptRecords } from '../core/kept-records';
import { SessionService } from '../core/session.service';
import { loadOnTryAgain } from '../testing/failed-load';
import { openRequest, pendingRequest } from '../testing/http';
import { missingRecordNotice } from '../testing/missing-record';
import { FakeMap, FakeMapEngine, provideFakeMapEngine } from '../testing/map';
import { Site } from '../core/site';

const url = '/api/places/pl2';

function place(overrides: Partial<PlacePageView> = {}): PlacePageView {
  return {
    id: 'pl2',
    version: 1,
    untrusted: { name: 'Maribojoc', alternativeNames: [], notes: null },
    latitude: null,
    longitude: null,
    ancestors: [{ id: 'pl1', parentPlaceId: null, untrusted: { name: 'Bohol' } }],
    children: [{ id: 'pl3', parentPlaceId: 'pl2', untrusted: { name: 'Jandig' }, latitude: null, longitude: null, factCount: 6, personCount: 6 }],
    factCount: 2,
    personCount: 3,
    citationCount: 1,
    withPlacesWithin: { factCount: 8, personCount: 9, citationCount: 1 },
    ...overrides,
  };
}

function link(id: string, citationId: string, recordDate?: string): CitationLinkView {
  return {
    citationLinkId: id,
    citationId,
    sourceId: 's1',
    recordDate: recordDate ? { normalized: recordDate, sortDate: recordDate, qualifier: 'exact', calendar: 'gregorian' } : null,
    locator: null,
    untrusted: { sourceTitle: 'Maribojoc registro' },
  };
}

function fact(id: string, type: string, kind: 'event' | 'state', who: [string, string, string][], date: string | null, citations: CitationLinkView[]): FactView {
  return {
    id,
    type,
    kind,
    untrusted: { value: null, notes: null },
    participants: who.map(([personId, role, name]) => ({ personId, role, sex: null, untrusted: { roleAsWritten: null, nameAsWritten: name } })),
    date: date ? { normalized: date, sortDate: date.slice(0, 10).padEnd(10, '-01').slice(0, 10), qualifier: 'exact', calendar: 'gregorian' } : null,
    order: 0,
    unsourced: citations.length === 0,
    citations,
  };
}

/** An answer to the read of a place's facts: one page of them, with the types counted from those given unless said otherwise. */
function factsPage(results: FactView[], overrides: Partial<PlaceFactsResult> = {}): PlaceFactsResult {
  const counts = new Map<string, number>();
  for (const f of results) {
    counts.set(f.type, (counts.get(f.type) ?? 0) + 1);
  }
  return { results, total: results.length, page: 1, pageSize: 50, types: [...counts].map(([type, count]) => ({ type, count })), places: [], ...overrides };
}

/** The parameters a request was sent with. */
function asked(request: TestRequest): Record<string, string | null> {
  return Object.fromEntries(request.request.params.keys().map((key) => [key, request.request.params.get(key)]));
}

@Component({ template: 'Places list' })
class PlacesListStub {}

describe('PlacePage', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), provideFakeMapEngine(), provideRouter([
        { path: 'places', component: PlacesListStub },
        { path: 'places/:placeId', component: PlacePage },
      ])],
    });
    hostConfirmations();
    http = TestBed.inject(HttpTestingController);
    signInAs('editor');
  });

  afterEach(() => {
    document.body.querySelectorAll('.cdk-overlay-container').forEach((c) => (c.innerHTML = ''));
  });

  function filterText(button: Element): string {
    return button.textContent!.replace(/\s+/g, ' ').trim();
  }

  function findFilter(root: ParentNode, label: string): HTMLButtonElement {
    return Array.from(root.querySelectorAll<HTMLButtonElement>('.fact-filters button')).find((b) => filterText(b) === label)!;
  }

  function findScope(root: ParentNode, label: string): HTMLButtonElement {
    return Array.from(root.querySelectorAll<HTMLButtonElement>('.facts-scope button')).find((b) => filterText(b) === label)!;
  }

  /** The page's read of the issues that show on the record, from the last `open`. */
  let issuesRead: TestRequest;

  async function open(body: PlacePageView | null, issues: IssueView[] = [], facts = factsPage([])): Promise<HTMLElement> {
    const harness = await RouterTestingHarness.create('/places/pl2');
    const request = await pendingRequest(http, url);
    if (body) {
      request.flush(body);
    } else {
      request.flush({ code: 'place_not_found', message: 'no' }, { status: 404, statusText: 'Not Found' });
    }
    await harness.fixture.whenStable();
    harness.detectChanges();
    // A place merged into another is left at once for that one's page, so its facts are not answered here.
    if (body?.id === 'pl2') {
      (await factsRequest()).flush(facts);
      await harness.fixture.whenStable();
      harness.detectChanges();
    }
    // A place merged into another is left at once for that one's page, so its issues are never read.
    if (body?.id === 'pl2' && TestBed.inject(SessionService).canEdit()) {
      issuesRead = await answerRecordIssues(http, issues);
      await harness.fixture.whenStable();
      harness.detectChanges();
    }
    return harness.routeNativeElement as HTMLElement;
  }

  /** Waits for the open read of the facts of a place. */
  function factsRequest(placeId = 'pl2'): Promise<TestRequest> {
    return openRequest(http, (r) => r.url === `/api/places/${placeId}/facts`);
  }

  it('keeps the type, the order and the page of the facts in the address', async () => {
    const harness = await RouterTestingHarness.create('/places/pl2');
    (await pendingRequest(http, url)).flush(place());
    const router = TestBed.inject(Router);
    const address = () => router.parseUrl(router.url).queryParams;
    const births = [fact('f1', 'birth', 'event', [['p1', 'child', 'Antonio']], '1891', [])];
    const types = [
      { type: 'birth', count: 70 },
      { type: 'marriage', count: 50 },
    ];

    const first = await factsRequest();
    expect(asked(first)).toEqual({ scope: 'here', pageSize: '50' });
    first.flush(factsPage(births, { total: 120, types }));
    await harness.fixture.whenStable();
    harness.detectChanges();
    const el = harness.routeNativeElement as HTMLElement;
    expect(el.querySelector('app-list-pager .range')!.textContent!.trim()).toBe('1\u201350 of 120 facts');

    el.querySelector<HTMLButtonElement>('button[aria-label="Next page"]')!.click();
    const second = await factsRequest();
    expect(asked(second)).toEqual({ scope: 'here', page: '2', pageSize: '50' });
    expect(address()).toEqual({ page: '2' });
    second.flush(factsPage(births, { total: 120, page: 2, types }));
    await harness.fixture.whenStable();
    harness.detectChanges();

    findFilter(el, 'Marriage 50').click();
    const filtered = await factsRequest();
    expect(asked(filtered)).toEqual({ scope: 'here', type: 'marriage', pageSize: '50' });
    expect(address()).toEqual({ type: 'marriage' });
    filtered.flush(factsPage(births, { total: 50, types }));
    await harness.fixture.whenStable();
    harness.detectChanges();
    expect(el.querySelector('app-list-pager .range')!.textContent!.trim()).toBe('1\u201350 of 50 facts');

    el.querySelector<HTMLButtonElement>('button.sort-date')!.click();
    const newestFirst = await factsRequest();
    expect(asked(newestFirst)).toEqual({ scope: 'here', type: 'marriage', dir: 'desc', pageSize: '50' });
    expect(address()).toEqual({ type: 'marriage', dir: 'desc' });

    newestFirst.flush(factsPage(births, { total: 120, types }));
    await harness.fixture.whenStable();
    harness.detectChanges();
    el.querySelector<HTMLButtonElement>('button[aria-label="Next page"]')!.click();
    (await factsRequest()).flush(factsPage(births, { total: 120, page: 2, types }));
    await harness.fixture.whenStable();
    harness.detectChanges();

    findScope(el, 'Including places within 8').click();
    const within = await factsRequest();
    expect(asked(within)).toEqual({ scope: 'within', type: 'marriage', dir: 'desc', pageSize: '50' });
    expect(address()).toEqual({ scope: 'within', type: 'marriage', dir: 'desc' });

    await harness.navigateByUrl('/places');
    await harness.navigateByUrl('/places/pl2?scope=within&type=marriage&dir=desc&page=2');
    (await pendingRequest(http, url)).flush(place());
    expect(asked(await factsRequest())).toEqual({ scope: 'within', type: 'marriage', dir: 'desc', page: '2', pageSize: '50' });
  });

  it('drops a type the place has no fact of', async () => {
    const harness = await RouterTestingHarness.create('/places/pl2?type=burial');
    (await pendingRequest(http, url)).flush(place());

    const first = await factsRequest();
    expect(asked(first)).toEqual({ scope: 'here', type: 'burial', pageSize: '50' });
    first.flush(factsPage([], { types: [{ type: 'birth', count: 1 }] }));

    const second = await factsRequest();
    expect(asked(second)).toEqual({ scope: 'here', pageSize: '50' });
    expect(TestBed.inject(Router).url).toBe('/places/pl2');
    harness.detectChanges();
    const el = harness.routeNativeElement as HTMLElement;
    expect(el.textContent).not.toContain('No facts are recorded here.');
    second.flush(factsPage([fact('f1', 'birth', 'event', [['p1', 'child', 'Antonio']], '1891', [])]));
    await harness.fixture.whenStable();
    harness.detectChanges();
    expect(Array.from(el.querySelectorAll('.fact-type')).map((e) => e.textContent!.trim())).toEqual(['Birth']);
  });

  it('switches between the facts here and those of places within', async () => {
    const harness = await RouterTestingHarness.create('/places/pl2');
    (await pendingRequest(http, url)).flush(place({ withPlacesWithin: { factCount: 9, personCount: 7, citationCount: 4 } }));
    const here = { ...fact('f1', 'birth', 'event', [['p1', 'child', 'Antonio']], '1891', []), place: { id: 'pl2', parentPlaceId: 'pl1', untrusted: { name: 'Maribojoc' } } };
    const below = { ...fact('f2', 'death', 'event', [['p2', 'deceased', 'Aleja']], '1950', []), place: { id: 'pl9', parentPlaceId: 'pl3', untrusted: { name: 'Tinago' } } };

    const first = await factsRequest();
    expect(asked(first)).toEqual({ scope: 'here', pageSize: '50' });
    first.flush(factsPage([here]));
    await harness.fixture.whenStable();
    harness.detectChanges();
    const el = harness.routeNativeElement as HTMLElement;
    const counts = () => el.querySelector('.counts')!.textContent!.trim();
    expect(el.querySelector('#facts-here-heading')!.textContent!.trim()).toBe('Facts');
    expect(Array.from(el.querySelectorAll('.facts-scope button')).map(filterText)).toEqual(['Here 2', 'Including places within 9']);
    expect(findScope(el, 'Here 2').getAttribute('data-state')).toBe('on');
    expect(counts()).toBe('2 facts \u00b7 3 people \u00b7 1 citation \u00b7 1 place within');

    findScope(el, 'Including places within 9').click();
    const within = await factsRequest();
    expect(asked(within)).toEqual({ scope: 'within', pageSize: '50' });
    expect(TestBed.inject(Router).url).toBe('/places/pl2?scope=within');
    within.flush(factsPage([here, below], { places: [{ id: 'pl9', untrusted: { names: ['Tinago', 'Jandig'] } }] }));
    await harness.fixture.whenStable();
    harness.detectChanges();
    expect(counts()).toBe('9 facts \u00b7 7 people \u00b7 4 citations \u00b7 1 place within');
    const rows = Array.from(el.querySelectorAll('.fact-row'));
    expect(rows[0].querySelector('.fact-place')).toBeNull();
    const link = rows[1].querySelector('a.fact-place')!;
    expect(link.textContent!.trim()).toBe('Tinago, Jandig');
    expect(link.getAttribute('href')).toBe('/places/pl9');
    expect(el.querySelector('.rail')!.textContent).toContain('Counts include the places inside each.');
  });

  it('opens on the places within when nothing is recorded here', async () => {
    const nothingHere = () => place({ factCount: 0, withPlacesWithin: { factCount: 6, personCount: 6, citationCount: 1 } });
    const harness = await RouterTestingHarness.create('/places/pl2');
    (await pendingRequest(http, url)).flush(nothingHere());
    const first = await factsRequest();
    expect(asked(first)).toEqual({ scope: 'within', pageSize: '50' });
    first.flush(factsPage([]));
    await harness.fixture.whenStable();
    harness.detectChanges();
    expect(findScope(harness.routeNativeElement!, 'Including places within 6').getAttribute('data-state')).toBe('on');

    await harness.navigateByUrl('/places');
    await harness.navigateByUrl('/places/pl2?scope=here');
    (await pendingRequest(http, url)).flush(nothingHere());
    expect(asked(await factsRequest())).toEqual({ scope: 'here', pageSize: '50' });
  });

  it('shows no switch when no place within has a fact', async () => {
    const harness = await RouterTestingHarness.create('/places/pl2?scope=within');
    (await pendingRequest(http, url)).flush(place({ withPlacesWithin: { factCount: 2, personCount: 3, citationCount: 1 } }));
    const request = await factsRequest();
    expect(asked(request)).toEqual({ scope: 'here', pageSize: '50' });
    request.flush(factsPage([]));
    await harness.fixture.whenStable();
    harness.detectChanges();
    const el = harness.routeNativeElement as HTMLElement;
    expect(el.querySelector('.facts-scope')).toBeNull();
    expect(el.querySelector('#facts-here-heading')!.textContent!.trim()).toBe('Facts here');
  });

  it('ignores address values it does not know and says when the facts cannot be read', async () => {
    const harness = await RouterTestingHarness.create('/places/pl2?scope=all&dir=up&page=x');
    (await pendingRequest(http, url)).flush(place());
    const request = await factsRequest();
    expect(asked(request)).toEqual({ scope: 'here', pageSize: '50' });
    request.flush(null, { status: 500, statusText: 'Server Error' });
    await harness.fixture.whenStable();
    harness.detectChanges();
    expect(harness.routeNativeElement!.textContent).toContain('Could not load the facts.');
  });

  it('shows the issues of the record', async () => {
    const issue = issueView('a', { ...namingPeople(['Ana Cruz'], { type: 'place', id: 'pl2' }), kind: 'living_name_in_text', detail: 'notes' });
    const el = await open(place(), [issue]);

    expectRecordIssues(issuesRead, { type: 'place', id: 'pl2' }, el.querySelector('header + app-issue-notice'), 'Notes name a living person: Ana Cruz');
  });

  it('says it was opened, and offers a pin before its other buttons', async () => {
    const el = await open(place());
    expectKeptRecordPage(http, el, { type: 'place', id: 'pl2' }, 'Maribojoc');
  });

  it('shows a viewer the place with no Edit, Delete or Merge button', async () => {
    signInAs('viewer');
    const el = await open(place());
    expect(el.querySelector('h1')!.textContent).toContain('Maribojoc');
    expect(findButton(el, 'Edit')).toBeUndefined();
    expect(el.querySelector('button.row-menu')).toBeNull();
  });

  it('shows a place with the places above and below it', async () => {
    const el = await open(place());
    expect(el.querySelector('h1')!.textContent).toContain('Maribojoc');
    const above = Array.from(el.querySelectorAll('.ancestors a'));
    expect(above.map((a) => a.textContent!.trim())).toEqual(['Bohol']);
    expect(above[0].getAttribute('href')).toBe('/places/pl1');
    const below = Array.from(el.querySelectorAll('.children a'));
    expect(below.map((a) => a.textContent!.trim())).toEqual(['Jandig']);
    expect(below[0].getAttribute('href')).toBe('/places/pl3');
    expect(el.querySelector('.counts')!.textContent!.trim()).toBe('2 facts · 3 people · 1 citation · 1 place within');
  });

  it('lists the facts at a place with filters by type and a date order that flips', async () => {
    const listed = [
      fact('f1', 'birth', 'event', [['p1', 'child', 'Antonio']], '1891', [link('l1', 'c1'), link('l2', 'c2')]),
      fact('f2', 'marriage', 'event', [['p1', 'groom', 'Antonio'], ['p2', 'bride', 'Aleja']], '1914-11-17', [link('l3', 'c1')]),
      fact('f3', 'residence', 'state', [['p2', 'subject', 'Aleja']], null, [link('l4', 'c1', '1920-05-01')]),
    ];
    const types = factsPage(listed).types;
    /** Answers the read the last choice asked for, and draws the answer. */
    async function answer(results: FactView[], params: Record<string, string>): Promise<void> {
      const request = await factsRequest();
      expect(asked(request)).toEqual({ scope: 'here', ...params, pageSize: '50' });
      request.flush(factsPage(results, { types }));
      await vi.waitFor(() => {
        TestBed.tick();
        expect(el.querySelectorAll('.fact-row').length).toBe(results.length);
      });
    }
    const el = await open(
      place({
        factCount: 3,
        personCount: 2,
        citationCount: 2,
      }),
      [],
      factsPage(listed),
    );
    expect(el.querySelector('header')!.contains(findButton(el, 'Edit')!)).toBe(true);
    expect(el.querySelector('.counts')!.textContent!.trim()).toBe('3 facts · 2 people · 2 citations · 1 place within');
    const filters = Array.from(el.querySelectorAll('.fact-filters button')).map(filterText);
    expect(filters).toEqual(['All 3', 'Birth 1', 'Marriage 1', 'Residence 1']);
    const rows = () => Array.from(el.querySelectorAll('.fact-row'));
    const kinds = () => rows().map((r) => r.querySelector('.fact-type')!.textContent!.trim());
    expect(kinds()).toEqual(['Birth', 'Marriage', 'Residence']);
    expect(rows()[2].querySelector('.fact-date')!.textContent).toContain('as of');

    el.querySelector<HTMLButtonElement>('button.sort-date')!.click();
    await answer([listed[1], listed[0], listed[2]], { dir: 'desc' });
    expect(kinds()).toEqual(['Marriage', 'Birth', 'Residence']);

    findFilter(el, 'Marriage 1').click();
    await answer([listed[1]], { type: 'marriage', dir: 'desc' });
    expect(kinds()).toEqual(['Marriage']);
    const who = rows()[0].querySelector('.fact-who')!;
    expect(Array.from(who.querySelectorAll('a')).map((a) => a.getAttribute('href'))).toEqual(['/persons/p1', '/persons/p2']);
    expect(who.textContent!.replace(/\s+/g, ' ').trim()).toBe('Antonio & Aleja');
    expect(rows()[0].querySelectorAll('.citation-chip').length).toBe(1);

    findFilter(el, 'All 3').click();
    await answer([listed[1], listed[0], listed[2]], { dir: 'desc' });
    const birth = rows().find((r) => r.textContent!.includes('Birth'))!;
    expect(birth.querySelectorAll('.citation-chip').length).toBe(0);
    findButton(birth as HTMLElement, '2 citations')!.click();
    TestBed.tick();
    expect(birth.querySelectorAll('.citation-chip').length).toBe(2);

    const below = el.querySelector('.children')!;
    expect(below.textContent).toContain('Jandig');
    expect(below.textContent!.replace(/\s+/g, ' ')).toContain('6 facts · 6 people');
  });

  it('says no citation only of an unsourced fact', async () => {
    const el = await open(
      place(),
      [],
      factsPage([
        { ...fact('f1', 'residence', 'state', [['p1', 'subject', 'María']], null, []), unsourced: false },
        fact('f2', 'residence', 'state', [['p2', 'subject', 'Juan']], null, []),
      ]),
    );
    const said = Array.from(el.querySelectorAll('.fact-row')).map((row) => [
      row.querySelector('.fact-who')!.textContent!.trim(),
      row.querySelector('.fact-citations')!.textContent!.trim(),
    ]);
    expect(said).toEqual([
      ['María', ''],
      ['Juan', 'no citation'],
    ]);
  });

  it('hides the type filter when all facts share one type and marks uncited facts', async () => {
    const el = await open(
      place({
        factCount: 1,
        personCount: 1,
        citationCount: 0,
        children: [],
        withPlacesWithin: { factCount: 1, personCount: 1, citationCount: 0 },
      }),
      [],
      factsPage([fact('f1', 'residence', 'state', [['p1', 'subject', 'María']], null, [])]),
    );
    expect(el.querySelector('.fact-filters')).toBeNull();
    expect(el.querySelector('.fact-citations')!.textContent).toContain('no citation');
    expect(el.querySelector('.counts')!.textContent!.trim()).toBe('1 fact · 1 person · 0 citations');
    expect(el.querySelector('.rail')!.textContent).toContain('No places inside Maribojoc.');
    expect(el.querySelector('.rail')!.textContent).not.toContain('Counts include');
  });

  it('falls back to showing remaining facts if a filtered type disappears after reload', async () => {
    const birth = fact('f1', 'birth', 'event', [['p1', 'child', 'Antonio']], '1891', [link('l1', 'c1')]);
    const marriage = fact('f2', 'marriage', 'event', [['p1', 'groom', 'Antonio'], ['p2', 'bride', 'Aleja']], '1914-11-17', [link('l2', 'c1')]);
    const el = await open(place({ factCount: 2 }), [], factsPage([birth, marriage]));
    const kinds = () => Array.from(el.querySelectorAll('.fact-type')).map((e) => e.textContent!.trim());
    findFilter(el, 'Marriage 1').click();
    (await factsRequest()).flush(factsPage([marriage], { types: factsPage([birth, marriage]).types }));
    await vi.waitFor(() => {
      TestBed.tick();
      expect(kinds()).toEqual(['Marriage']);
    });

    findButton(el, 'Edit')!.click();
    await dialogDrawn('app-place-dialog');
    document.body.querySelector<HTMLButtonElement>('app-place-dialog button[type="submit"]')!.click();
    http.expectOne(url).flush(null, noContent);
    (await pendingRequest(http, url)).flush(place({ factCount: 1 }));
    const reread = await factsRequest();
    expect(asked(reread)).toEqual({ scope: 'here', type: 'marriage', pageSize: '50' });
    reread.flush(factsPage([], { types: [{ type: 'birth', count: 1 }] }));
    const unfiltered = await factsRequest();
    expect(asked(unfiltered)).toEqual({ scope: 'here', pageSize: '50' });
    unfiltered.flush(factsPage([birth]));
    await vi.waitFor(() => {
      TestBed.tick();
      expect(el.querySelector('.fact-filters')).toBeNull();
      expect(kinds()).toEqual(['Birth']);
    });
  });

  it('starts another place with every fact shown, in date order', async () => {
    const birth = fact('f1', 'birth', 'event', [['p1', 'child', 'Antonio']], '1891', [link('l1', 'c1'), link('l2', 'c2')]);
    const marriage = fact('f2', 'marriage', 'event', [['p1', 'groom', 'Antonio'], ['p2', 'bride', 'Aleja']], '1914-11-17', [link('l3', 'c1')]);
    const harness = await RouterTestingHarness.create('/places/pl2');
    (await pendingRequest(http, url)).flush(place({ factCount: 2 }));
    (await factsRequest()).flush(factsPage([birth, marriage]));
    await harness.fixture.whenStable();
    harness.detectChanges();
    const el = harness.routeNativeElement as HTMLElement;
    el.querySelector<HTMLButtonElement>('button.sort-date')!.click();
    (await factsRequest()).flush(factsPage([marriage, birth]));
    await harness.fixture.whenStable();
    harness.detectChanges();
    findFilter(el, 'Birth 1').click();
    (await factsRequest()).flush(factsPage([birth], { types: factsPage([birth, marriage]).types }));
    await harness.fixture.whenStable();
    harness.detectChanges();
    findButton(el, '2 citations')!.click();
    TestBed.tick();

    await harness.navigateByUrl('/places/pl3');
    (await pendingRequest(http, '/api/places/pl3')).flush(
      place({
        id: 'pl3',
        untrusted: { name: 'Jandig', alternativeNames: [], notes: null },
        children: [],
        factCount: 2,
      }),
    );
    const another = await factsRequest('pl3');
    expect(asked(another)).toEqual({ scope: 'here', pageSize: '50' });
    another.flush(factsPage([birth, fact('f3', 'death', 'event', [['p3', 'deceased', 'Pedro']], '1950', [link('l5', 'c3')])]));
    await harness.fixture.whenStable();
    harness.detectChanges();
    const page = harness.routeNativeElement as HTMLElement;
    const kinds = Array.from(page.querySelectorAll('.fact-row')).map((r) => r.querySelector('.fact-type')!.textContent!.trim());
    expect(kinds).toEqual(['Birth', 'Death']);
    expect(findFilter(page, 'All 2').getAttribute('data-state')).toBe('on');
    expect(findFilter(page, 'Birth 1').getAttribute('data-state')).toBe('off');
    expect(page.querySelectorAll('.citation-chip').length).toBe(1);
    expect(findButton(page, '2 citations')).toBeTruthy();
  });

  it('shows the ancestors from the parent up to the root', async () => {
    const el = await open(
      place({
        ancestors: [
          { id: 'pl1', parentPlaceId: 'pl0', untrusted: { name: 'Bohol' } },
          { id: 'pl0', parentPlaceId: null, untrusted: { name: 'Philippines' } },
        ],
      }),
    );
    expect(Array.from(el.querySelectorAll('.ancestors a')).map((a) => a.textContent!.trim())).toEqual(['Bohol', 'Philippines']);
  });

  it('deletes a place nothing is in and explains why one in use cannot be', async () => {
    const used = await open(place());
    const usedItems = openRowMenu(used);
    const disabledDelete = usedItems.find((b) => b.textContent!.includes('Delete place'))!;
    expect(disabledDelete.disabled).toBe(true);
    expect(disabledDelete.textContent).toContain('Move or remove its facts and the places in it first.');
    TestBed.inject(Router).navigateByUrl('/places');
    await vi.waitFor(() => expect(TestBed.inject(Router).url).toBe('/places'));
    passOverKeptRecords(http);
    http.verify();

    TestBed.inject(Router).navigateByUrl('/places/pl2');
    (await pendingRequest(http, url)).flush(
      place({ factCount: 0, children: [], withPlacesWithin: { factCount: 0, personCount: 0, citationCount: 0 } }),
    );
    await vi.waitFor(() => {
      TestBed.tick();
      expect(document.body.querySelector('button.row-menu')).not.toBeNull();
    });
    const el = document.body;
    expect(el.querySelector('.counts')!.textContent!.trim()).toBe('No facts or sub-places yet');
    const deleteItem = menuItem(el, 'Delete place')!;
    expect(deleteItem.disabled).toBe(false);
    expect(deleteItem.textContent).not.toContain('Move or remove its facts and the places in it first.');
    deleteItem.click();
    await dialogDrawn(confirmDialog);
    expect(document.body.querySelector(confirmDialog)!.textContent).toContain('Delete Maribojoc?');
    findButton(document.body.querySelector<HTMLElement>(confirmDialog)!, 'Delete')!.click();
    const request = await pendingRequest(http, url);
    expect(request.request.method).toBe('DELETE');
    request.flush(null, noContent);
    await vi.waitFor(() => expect(TestBed.inject(Router).url).toBe('/places'));
    await vi.waitFor(() => expect(document.body.textContent).toContain('Places list'));
  });

  it('renames a place and moves it under another', async () => {
    const el = await open(place());
    findButton(el, 'Edit')!.click();
    await dialogDrawn('app-place-dialog');
    expect(document.body.querySelector<HTMLInputElement>('#place-name')!.value).toBe('Maribojoc');
    typeInto('#place-name', 'Loon');
    document.body.querySelector<HTMLButtonElement>('app-place-dialog app-place-picker button.clear')!.click();
    TestBed.tick();
    typeInto('app-place-dialog app-place-picker input', 'cebu');
    (await pendingRequest(http, '/api/search?q=cebu&kind=place')).flush({
      kind: 'place',
      truncated: false,
      results: [{ id: 'pl9', sex: null, lifeStatus: null, parentPlaceId: null, untrusted: { nameAsWritten: 'Cebu', writtenAs: null, writtenInSourceTitle: null, parentNames: [] } }],
    });
    TestBed.tick();
    document.body.querySelector<HTMLElement>('[role="option"]')!.click();
    document.body.querySelector<HTMLButtonElement>('app-place-dialog button[type="submit"]')!.click();
    const put = http.expectOne(url);
    expect(put.request.method).toBe('PUT');
    expect(put.request.body).toEqual({ name: 'Loon', parentPlaceId: 'pl9', alternativeNames: [], notes: null, latitude: null, longitude: null });
    put.flush(null, noContent);
    (await pendingRequest(http, url)).flush(place({ untrusted: { name: 'Loon', alternativeNames: [], notes: null } }));
    await vi.waitFor(() => {
      TestBed.tick();
      expect(el.querySelector('h1')!.textContent).toContain('Loon');
    });
  });

  it('shows a place\'s notes in the rail and edits them in the dialog', async () => {
    const el = await open(place());
    expect(el.querySelector('.place-notes')).toBeNull();
    findButton(el, 'Edit')!.click();
    await dialogDrawn('app-place-dialog');
    expect(document.body.querySelector<HTMLTextAreaElement>('#place-notes')!.value).toBe('');
    typeInto('#place-notes', '  Baptisms at the parish of San Vicente.\nCivil records from 1885.  ');
    document.body.querySelector<HTMLButtonElement>('app-place-dialog button[type="submit"]')!.click();
    const put = http.expectOne(url);
    expect(put.request.body).toEqual({
      name: 'Maribojoc',
      parentPlaceId: 'pl1',
      alternativeNames: [],
      notes: 'Baptisms at the parish of San Vicente.\nCivil records from 1885.',
      latitude: null,
      longitude: null,
    });
    put.flush(null, noContent);
    const notes = 'Baptisms at the parish of San Vicente.\nCivil records from 1885.';
    (await pendingRequest(http, url)).flush(place({ untrusted: { name: 'Maribojoc', alternativeNames: [], notes } }));
    await vi.waitFor(() => {
      TestBed.tick();
      expect(el.querySelector('.place-notes h2')!.textContent!.trim()).toBe('Notes');
      expect(el.querySelector('.place-notes p.notes')!.textContent).toBe(notes);
    });

    findButton(el, 'Edit')!.click();
    await vi.waitFor(() => expect(document.body.querySelector<HTMLTextAreaElement>('#place-notes')!.value).toBe(notes));
    typeInto('#place-notes', '   ');
    document.body.querySelector<HTMLButtonElement>('app-place-dialog button[type="submit"]')!.click();
    const cleared = http.expectOne(url);
    expect(cleared.request.body).toEqual({ name: 'Maribojoc', parentPlaceId: 'pl1', alternativeNames: [], notes: null, latitude: null, longitude: null });
    cleared.flush(null, noContent);
    (await pendingRequest(http, url)).flush(place());
  });

  it('starts the dialog on the place\'s parent and sends none when it is cleared', async () => {
    const el = await open(place());
    findButton(el, 'Edit')!.click();
    await dialogDrawn('app-place-dialog');
    expect(document.body.querySelector('app-place-dialog')!.textContent).toContain('Bohol');
    document.body.querySelector<HTMLButtonElement>('app-place-dialog app-place-picker button.clear')!.click();
    document.body.querySelector<HTMLButtonElement>('app-place-dialog button[type="submit"]')!.click();
    const put = http.expectOne(url);
    expect(put.request.body).toEqual({ name: 'Maribojoc', parentPlaceId: null, alternativeNames: [], notes: null, latitude: null, longitude: null });
    put.flush(null, noContent);
    (await pendingRequest(http, url)).flush(place({ ancestors: [] }));
  });

  it("shows the server's message when a place would sit under itself", async () => {
    const el = await open(place());
    findButton(el, 'Edit')!.click();
    await dialogDrawn('app-place-dialog');
    document.body.querySelector<HTMLButtonElement>('app-place-dialog button[type="submit"]')!.click();
    http
      .expectOne(url)
      .flush({ code: 'invalid_parent', message: 'A place cannot sit under itself.' }, { status: 400, statusText: 'Bad Request' });
    await new Promise((resolve) => setTimeout(resolve));
    TestBed.tick();
    const dialog = document.body.querySelector('app-place-dialog')!;
    expect(dialog.textContent).toContain('A place cannot sit under itself.');
    expect(dialog.querySelector<HTMLButtonElement>('button[type="submit"]')!.disabled).toBe(false);
  });

  it('lists other names and swaps one with the main name', async () => {
    const names = { name: 'Maribojoc', alternativeNames: ['Malabojoc', 'Mariboxoc'], notes: null };
    const el = await open(place({ untrusted: names }));
    expect(el.querySelector('.also-written')!.textContent!.trim()).toBe('Also written: Malabojoc, Mariboxoc');
    const others = () =>
      Array.from(document.body.querySelectorAll<HTMLInputElement>('app-place-dialog input[aria-label="Other name"]')).map((i) => i.value);
    const dialogButtons = (text: string) =>
      Array.from(document.body.querySelectorAll<HTMLButtonElement>('app-place-dialog button')).filter((b) => b.textContent!.trim() === text);

    findButton(el, 'Edit')!.click();
    await dialogDrawn('app-place-dialog');
    const otherNamesGroup = document.body.querySelector('app-place-dialog [role="group"][aria-labelledby]')!;
    expect(document.getElementById(otherNamesGroup.getAttribute('aria-labelledby')!)!.textContent!.trim()).toBe('Other names');
    expect(others()).toEqual(['Malabojoc', 'Mariboxoc']);
    dialogButtons('Make main')[1].click();
    TestBed.tick();
    expect(document.body.querySelector<HTMLInputElement>('#place-name')!.value).toBe('Mariboxoc');
    expect(others()).toEqual(['Malabojoc', 'Maribojoc']);
    document.body.querySelector<HTMLButtonElement>('app-place-dialog button[type="submit"]')!.click();
    const swap = http.expectOne(url);
    expect(swap.request.body).toEqual({ name: 'Mariboxoc', parentPlaceId: 'pl1', alternativeNames: ['Malabojoc', 'Maribojoc'], notes: null, latitude: null, longitude: null });
    swap.flush(null, noContent);
    (await pendingRequest(http, url)).flush(place({ untrusted: { name: 'Mariboxoc', alternativeNames: ['Malabojoc', 'Maribojoc'], notes: null } }));
    await vi.waitFor(() => {
      TestBed.tick();
      expect(el.querySelector('.also-written')!.textContent!.trim()).toBe('Also written: Malabojoc, Maribojoc');
    });

    findButton(el, 'Edit')!.click();
    await vi.waitFor(() => expect(others()).toEqual(['Malabojoc', 'Maribojoc']));
    dialogButtons('Add another name')[0].click();
    TestBed.tick();
    const boxes = document.body.querySelectorAll<HTMLInputElement>('app-place-dialog input[aria-label="Other name"]');
    boxes[2].value = 'Malabohoc';
    boxes[2].dispatchEvent(new Event('input'));
    document.body.querySelectorAll<HTMLButtonElement>('app-place-dialog button[aria-label="Remove other name"]')[1].click();
    TestBed.tick();
    expect(others()).toEqual(['Malabojoc', 'Malabohoc']);
    document.body.querySelector<HTMLButtonElement>('app-place-dialog button[type="submit"]')!.click();
    const edited = http.expectOne(url);
    expect(edited.request.body).toEqual({ name: 'Mariboxoc', parentPlaceId: 'pl1', alternativeNames: ['Malabojoc', 'Malabohoc'], notes: null, latitude: null, longitude: null });
    edited.flush(null, noContent);
    (await pendingRequest(http, url)).flush(place());
  });

  it('merges a place into another and shows the one that stays', async () => {
    const el = await open(place({ untrusted: { name: 'Malabojoc', alternativeNames: ['Maribojok'], notes: null } }));
    menuItem(el, 'Merge into another place…')!.click();
    await dialogDrawn('app-merge-place-dialog');
    const dialog = document.body.querySelector<HTMLElement>('app-merge-place-dialog')!;
    expect(findButton(dialog, 'Merge')!.disabled).toBe(true);

    typeInto('app-merge-place-dialog app-place-picker input', 'mari');
    (await pendingRequest(http, '/api/search?q=mari&kind=place')).flush({
      kind: 'place',
      truncated: false,
      results: [{ id: 'pl7', sex: null, lifeStatus: null, parentPlaceId: 'pl1', untrusted: { nameAsWritten: 'Maribojoc', writtenAs: null, writtenInSourceTitle: null, parentNames: ['Bohol'] } }],
    });
    TestBed.tick();
    expect(Array.from(document.body.querySelectorAll('[role="option"]')).some((o) => o.classList.contains('create'))).toBe(false);
    document.body.querySelector<HTMLElement>('[role="option"]')!.click();
    (await pendingRequest(http, '/api/places/pl7')).flush(
      place({ id: 'pl7', untrusted: { name: 'Maribojoc', alternativeNames: ['Malabojoc'], notes: null }, children: [], factCount: 5 }),
    );
    await vi.waitFor(() => {
      TestBed.tick();
      expect(dialog.textContent).toContain('Moves 2 facts, 1 place and 1 name');
    });
    expect(dialog.querySelector('.kept')!.textContent).toContain('Maribojoc');
    expect(dialog.querySelector('.kept')!.textContent).toContain('In Bohol');

    findButton(dialog, 'Merge')!.click();
    const post = http.expectOne('/api/places/pl2/merge');
    expect(post.request.method).toBe('POST');
    expect(post.request.body).toEqual({ intoPlaceId: 'pl7' });
    const reread = vi.spyOn(TestBed.inject(KeptRecords), 'rereadPins');
    post.flush(null, noContent);
    await vi.waitFor(() => expect(TestBed.inject(Router).url).toBe('/places/pl7'));
    expect(reread).toHaveBeenCalledOnce();
    (await pendingRequest(http, '/api/places/pl7')).flush(place({ id: 'pl7', untrusted: { name: 'Maribojoc', alternativeNames: ['Malabojoc', 'Maribojok'], notes: null } }));
  });

  it('edits coordinates in PlaceDialog and warns on differing coordinates in MergePlaceDialog', async () => {
    const el = await open(place({ latitude: 9.744167, longitude: -123.84 }));
    expect(el.querySelector('.coordinates')!.textContent!.trim()).toBe('9.744167° N, 123.84° W');
    findButton(el, 'Edit')!.click();
    await dialogDrawn('app-place-dialog');
    const dialog = document.body.querySelector<HTMLElement>('app-place-dialog')!;
    const box = (name: string) => dialog.querySelector<HTMLInputElement>(`#place-${name}`)!;
    const errors = () => Array.from(dialog.querySelectorAll('hlm-field-error')).map((e) => e.textContent!.trim());
    const save = () => {
      dialog.querySelector<HTMLButtonElement>('button[type="submit"]')!.click();
      TestBed.tick();
    };
    expect([box('latitude').value, box('longitude').value]).toEqual(['9.744167', '-123.84']);

    // Nothing is sent while half the pair is missing, or a value is not a number of degrees in range.
    for (const [latitude, longitude, expected] of [
      ['', '-123.84', ['Enter a latitude too, or clear the longitude.']],
      ['9.7', ' ', ['Enter a longitude too, or clear the latitude.']],
      ['90.1', '-180.5', ['Enter a latitude from -90 to 90.', 'Enter a longitude from -180 to 180.']],
      ['9,7', '123', ['Enter a latitude from -90 to 90.']],
      ['north', '', ['Enter a latitude from -90 to 90.']],
    ] as const) {
      typeInto('#place-latitude', latitude);
      typeInto('#place-longitude', longitude);
      save();
      expect(errors()).toEqual(expected);
      http.expectNone(url);
    }

    typeInto('#place-latitude', ' 0 ');
    typeInto('#place-longitude', '-0.5');
    save();
    expect(errors()).toEqual([]);
    const put = http.expectOne(url);
    expect(put.request.body).toEqual({ name: 'Maribojoc', parentPlaceId: 'pl1', alternativeNames: [], notes: null, latitude: 0, longitude: -0.5 });
    put.flush(null, noContent);
    (await pendingRequest(http, url)).flush(place({ latitude: 9.744167, longitude: 123.84 }));
    await vi.waitFor(() => {
      TestBed.tick();
      expect(el.querySelector('.coordinates')!.textContent!.trim()).toBe('9.744167° N, 123.84° E');
    });

    menuItem(el, 'Merge into another place…')!.click();
    await dialogDrawn('app-merge-place-dialog');
    const merge = document.body.querySelector<HTMLElement>('app-merge-place-dialog')!;
    const choose = async (kept: Partial<PlacePageView>) => {
      merge.querySelector<HTMLButtonElement>('app-place-picker button.clear')?.click();
      TestBed.tick();
      typeInto('app-merge-place-dialog app-place-picker input', 'loon');
      (await pendingRequest(http, '/api/search?q=loon&kind=place')).flush({
        kind: 'place',
        truncated: false,
        results: [{ id: 'pl7', sex: null, lifeStatus: null, parentPlaceId: null, untrusted: { nameAsWritten: 'Loon', writtenAs: null, writtenInSourceTitle: null, parentNames: [] } }],
      });
      TestBed.tick();
      document.body.querySelector<HTMLElement>('[role="option"]')!.click();
      (await pendingRequest(http, '/api/places/pl7')).flush(place({ id: 'pl7', untrusted: { name: 'Loon', alternativeNames: [], notes: null }, ...kept }));
      await vi.waitFor(() => {
        TestBed.tick();
        expect(merge.querySelector('.kept')).not.toBeNull();
      });
      return merge.querySelector('.coordinates')?.textContent!.replace(/\s+/g, ' ').trim();
    };
    expect(await choose({ latitude: 9.8, longitude: 123.8 })).toBe(
      'Loon keeps its coordinates, 9.8° N, 123.8° E. Those of Maribojoc, 9.744167° N, 123.84° E, are dropped.',
    );
    expect(await choose({ latitude: 9.744167, longitude: 123.84 })).toBeUndefined();
    expect(await choose({})).toBe('Loon has no coordinates and gets 9.744167° N, 123.84° E.');
  });

  describe('with maps', () => {
    const child = place().children[0];

    /** Turns maps on, as an admin does for the whole site. */
    function turnMapsOn(): FakeMapEngine {
      TestBed.inject(Site).maps.set({ enabled: true, lightStyleUrl: '/styles/light.json', darkStyleUrl: '/styles/light.json' });
      return TestBed.inject(FakeMapEngine);
    }

    /** Waits for the map of that number to start, and for its style to load. */
    async function drawnMap(engine: FakeMapEngine, number = 1): Promise<FakeMap> {
      await vi.waitFor(() => {
        TestBed.tick();
        expect(engine.maps).toHaveLength(number);
      });
      const map = engine.maps[number - 1];
      map.finishStyle();
      return map;
    }

    /** The names and places of the pins on the map, from the bottom one up. */
    function pins(map: FakeMap): [string | undefined, number[]][] {
      const [source] = [...map.sources.values()] as { data: { features: { properties: { name?: string }; geometry: { coordinates: number[] } }[] } }[];
      return source.data.features.map((feature) => [feature.properties.name, feature.geometry.coordinates]);
    }

    /** Opens the dialog that edits the place. */
    async function openDialog(el: HTMLElement): Promise<HTMLElement> {
      findButton(el, 'Edit')!.click();
      await dialogDrawn('app-place-dialog');
      return document.body.querySelector<HTMLElement>('app-place-dialog')!;
    }

    function typedCoordinates(dialog: HTMLElement): string[] {
      return ['latitude', 'longitude'].map((name) => dialog.querySelector<HTMLInputElement>(`#place-${name}`)!.value);
    }

    it('shows PlaceMiniMap and dialog picker only when maps are enabled and coordinates exist', async () => {
      const engine = turnMapsOn();
      const el = await open(place({ latitude: 9.744167, longitude: 123.84 }));
      const miniMap = await drawnMap(engine);
      expect(pins(miniMap)).toEqual([['Maribojoc', [123.84, 9.744167]]]);
      expect(el.querySelector('app-place-mini-map a')!.getAttribute('href')).toBe('/places/map?place=pl2');

      const dialog = await openDialog(el);
      const toggle = findButton(dialog, 'Pick on map')!;
      expect(toggle.getAttribute('aria-expanded')).toBe('false');
      expect(dialog.querySelector('app-coordinate-picker-map')).toBeNull();
      toggle.click();
      const picker = await drawnMap(engine, 2);
      expect(toggle.getAttribute('aria-expanded')).toBe('true');
      expect(pins(picker)).toEqual([[undefined, [123.84, 9.744167]]]);

      // A click that lands on the pin moves it too, as when it is off by a little.
      const [layerId] = picker.layers.keys();
      picker.under = [{ layer: { id: layerId }, properties: {}, geometry: { type: 'Point', coordinates: [123.84, 9.744167] } }];
      picker.fire('click', { point: { x: 1, y: 1 }, lngLat: { lng: -0.12345678, lat: 51.5000004 } });
      TestBed.tick();
      expect(typedCoordinates(dialog)).toEqual(['51.5', '-0.123457']);
      expect(pins(picker)).toEqual([[undefined, [-0.123457, 51.5]]]);
      dialog.querySelector<HTMLButtonElement>('button[type="submit"]')!.click();
      expect(http.expectOne(url).request.body).toMatchObject({ latitude: 51.5, longitude: -0.123457 });
    });

    it('shows no map and no picker while maps are off, where coordinates can still be typed', async () => {
      const engine = TestBed.inject(FakeMapEngine);
      const el = await open(place({ latitude: 9.744167, longitude: 123.84, children: [{ ...child, latitude: 9.76, longitude: 123.86 }] }));
      const dialog = await openDialog(el);
      expect(el.querySelector('app-place-mini-map')).toBeNull();
      expect(findButton(dialog, 'Pick on map')).toBeUndefined();
      expect(engine.loads).toBe(0);

      typeInto('#place-latitude', '9.75');
      dialog.querySelector<HTMLButtonElement>('button[type="submit"]')!.click();
      expect(http.expectOne(url).request.body).toMatchObject({ latitude: 9.75, longitude: 123.84 });
    });

    it('shows no map of a place that has no coordinates and no mapped place directly in it, and loads none until one is picked on', async () => {
      const engine = turnMapsOn();
      const el = await open(place());
      const dialog = await openDialog(el);
      await new Promise((resolve) => setTimeout(resolve, 50));
      TestBed.tick();
      expect(el.querySelector('app-place-mini-map')).toBeNull();
      expect(engine.loads).toBe(0);

      const toggle = findButton(dialog, 'Pick on map')!;
      toggle.click();
      const picker = await drawnMap(engine);
      expect(pins(picker)).toEqual([]);
      typeInto('#place-latitude', '9.75');
      typeInto('#place-longitude', '123.8');
      TestBed.tick();
      expect(pins(picker)).toEqual([[undefined, [123.8, 9.75]]]);
      // The map stays where the user has moved it to.
      expect(picker.moves).toEqual([]);

      toggle.click();
      TestBed.tick();
      expect(picker.removed).toBe(true);
      expect(typedCoordinates(dialog)).toEqual(['9.75', '123.8']);
    });

    it('fits the mapped places directly in the place on the map, and names the one clicked', async () => {
      const engine = turnMapsOn();
      await open(
        place({
          latitude: 9.744167,
          longitude: 123.84,
          children: [{ ...child, latitude: 9.76, longitude: 123.86 }, { ...child, id: 'pl4', untrusted: { name: 'Lincod' } }],
        }),
      );
      const map = await drawnMap(engine);
      expect(pins(map)).toEqual([['Jandig', [123.86, 9.76]], ['Maribojoc', [123.84, 9.744167]]]);
      expect(map.options.bounds).toEqual([[123.84, 9.744167], [123.86, 9.76]]);

      const [layerId] = map.layers.keys();
      map.under = [{ layer: { id: layerId }, properties: { name: 'Jandig' }, geometry: { type: 'Point', coordinates: [123.86, 9.76] } }];
      map.fire('click', { point: { x: 1, y: 1 }, lngLat: { lng: 123.86, lat: 9.76 } });
      expect(engine.popups[0].content!.textContent).toBe('Jandig');
    });

    it.each([
      { ancestors: [], expected: 5 },
      { ancestors: ['Bohol'], expected: 8 },
      { ancestors: ['Bohol', 'Philippines'], expected: 12 },
      { ancestors: ['Bohol', 'Visayas', 'Philippines'], expected: 12 },
    ])('looks closer at one place alone the more places it is in: $ancestors', async ({ ancestors, expected }) => {
      const engine = turnMapsOn();
      await open(
        place({ latitude: 9.7, longitude: 123.8, ancestors: ancestors.map((name, i) => ({ id: `a${i}`, parentPlaceId: null, untrusted: { name } })) }),
      );
      expect((await drawnMap(engine)).options).toMatchObject({ center: [123.8, 9.7], zoom: expected });
    });

    it('looks at a mapped place alone in one with no coordinates as closely as on its own page', async () => {
      const engine = turnMapsOn();
      await open(place({ ancestors: [], children: [{ ...child, latitude: 9.76, longitude: 123.86 }] }));
      const map = await drawnMap(engine);
      expect(pins(map)).toEqual([['Jandig', [123.86, 9.76]]]);
      expect(map.options).toMatchObject({ center: [123.86, 9.76], zoom: 8 });
    });
  });

  it('never asks before closing the merge dialog', async () => {
    const el = await open(place());
    menuItem(el, 'Merge into another place…')!.click();
    await dialogDrawn('app-merge-place-dialog');
    typeInto('app-merge-place-dialog app-place-picker input', 'mari');
    (await pendingRequest(http, '/api/search?q=mari&kind=place')).flush({
      kind: 'place',
      truncated: false,
      results: [{ id: 'pl7', sex: null, lifeStatus: null, parentPlaceId: 'pl1', untrusted: { nameAsWritten: 'Maribojoc', writtenAs: null, writtenInSourceTitle: null, parentNames: ['Bohol'] } }],
    });
    TestBed.tick();
    document.body.querySelector<HTMLElement>('[role="option"]')!.click();
    (await pendingRequest(http, '/api/places/pl7')).flush(place({ id: 'pl7' }));
    cancelDialog('app-merge-place-dialog');
    await dialogGone('app-merge-place-dialog');
  });

  it('asks before closing the place dialog once another name has text', async () => {
    const el = await open(place());
    const openEdit = async () => {
      findButton(el, 'Edit')!.click();
      await dialogDrawn('app-place-dialog');
    };
    const addName = () => {
      findButton(document.body.querySelector('app-place-dialog')!, 'Add another name')!.click();
      TestBed.tick();
    };

    await openEdit();
    addName();
    cancelDialog('app-place-dialog');
    await dialogGone('app-place-dialog');

    await openEdit();
    addName();
    typeInto('app-place-dialog input[aria-label="Other name"]', 'Malabohoc');
    cancelDialog('app-place-dialog');
    await answerDiscardQuestion('Discard');
    await dialogGone('app-place-dialog');
    http.expectNone(url);
  });

  it("goes to the kept place when a merged place's address is opened", async () => {
    await open(place({ id: 'pl7' }));
    await vi.waitFor(() => expect(TestBed.inject(Router).url).toBe('/places/pl7'));
    (await pendingRequest(http, '/api/places/pl7')).flush(place({ id: 'pl7' }));
  });

  it('loads the place when Try again is pressed after a failure', async () => {
    const harness = await RouterTestingHarness.create('/places/pl2');
    const el = await loadOnTryAgain(harness, http, url, place());
    expect(el.querySelector('h1')?.textContent).toContain('Maribojoc');
  });

  it('shows a message for an unknown place', async () => {
    const el = await open(null);
    expect(missingRecordNotice(el)).toEqual({
      heading: 'No such place',
      words: 'It may have been deleted or merged.',
      link: ['See all places', '/places'],
    });
    expect(findButton(el, 'Edit')).toBeUndefined();
  });
});
