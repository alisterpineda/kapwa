import '../testing/layout';
import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, TestRequest, provideHttpClientTesting } from '@angular/common/http/testing';
import { By } from '@angular/platform-browser';
import { Router, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { Subject } from 'rxjs';
import { routes } from '../app.routes';
import { CitationView, PersonView, RepositoryPageView, MemoTableItem, SourcePageView } from '../core/models';
import { clearOverlays, dialogDrawn, findButton, typeInto } from '../testing/dialog';
import { openRequest, pendingRequest } from '../testing/http';
import { memoItem } from '../testing/memo';
import { LinkedMemos } from './linked-memos';

const listUrl = '/api/memos/list';

function person(id = 'p1'): PersonView {
  return {
    id,
    sex: 'unknown',
    untrusted: { notes: null },
    lifeStatus: { status: 'deceased', reason: 'death', year: null },
    version: 1,
    photo: null,
    names: [{ id: 'n1', order: 0, untrusted: { nameAsWritten: 'Juan Cruz' }, type: null, sortKey: 'cruz juan', parts: [] }],
    facts: [],
    relationships: [],
    externalIds: [],
    namedIn: [],
    couples: [],
    associations: [],
    possibleMatches: [],
    masked: false,
  };
}

const source: SourcePageView = {
  id: 's1',
  version: 1,
  untrusted: { title: 'Maribojoc baptisms', notes: null },
  holdings: [],
  files: [],
  citations: [],
  isPrivate: false,
};

const repository: RepositoryPageView = {
  id: 'r1',
  version: 1,
  untrusted: { name: 'Archivo de Bohol', notes: null, url: null },
  sources: [],
};

const citation: CitationView = {
  id: 'c1',
  version: 1,
  source: { id: 's1', holdings: [], isPrivate: false, untrusted: { title: 'Libro de bautismos', notes: null } },
  isPrivate: false,
  untrusted: { locator: 'f. 84', notes: null, transcription: null },
  translations: [],
  repositories: [],
  media: [],
  names: [],
  cites: [],
};

/** Each page that lists memos, with the request for its record and the ID it filters and links by. */
const pages = [
  { address: '/persons/p1', url: '/api/persons/p1', body: person(), record: { personId: 'p1' } },
  { address: '/sources/s1', url: '/api/sources/s1', body: source, record: { sourceId: 's1' } },
  { address: '/repositories/r1', url: '/api/repositories/r1', body: repository, record: { repositoryId: 'r1' } },
  { address: '/citations/c1', url: '/api/citations/c1', body: citation, record: { citationId: 'c1' } },
];

type Page = (typeof pages)[number];

const memo = (id: string, title: string, overrides: Partial<MemoTableItem> = {}) => memoItem(id, { untrusted: { title }, ...overrides });

describe('LinkedMemos', () => {
  let http: HttpTestingController;
  let harness: RouterTestingHarness;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter(routes)] });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    clearOverlays();
    window.localStorage.clear();
  });

  async function settle(): Promise<HTMLElement> {
    await harness.fixture.whenStable();
    harness.detectChanges();
    return harness.routeNativeElement as HTMLElement;
  }

  const answerSession = (role = 'editor') =>
    vi.waitFor(() => http.expectOne('/api/auth/me').flush({ userId: 'u1', userName: 'owner', role }));

  async function open(page: Page, role = 'editor'): Promise<void> {
    harness = await RouterTestingHarness.create();
    const navigation = harness.navigateByUrl(page.address);
    await answerSession(role);
    (await pendingRequest(http, page.url)).flush(page.body);
    await navigation;
    await settle();
  }

  const listRequest = () => openRequest(http, (request) => request.url === listUrl);

  function answer(request: TestRequest, results: MemoTableItem[], total = results.length): void {
    request.flush({ results, total, page: Number(request.request.params.get('page')), pageSize: 200 });
  }

  const params = (request: TestRequest) =>
    Object.fromEntries(request.request.params.keys().map((key) => [key, request.request.params.get(key)]));

  const section = (el: HTMLElement) => el.querySelector<HTMLElement>('section.memos');

  const links = (el: HTMLElement) =>
    Array.from(section(el)!.querySelectorAll('li a')).map((a) => [a.getAttribute('href'), a.textContent!.trim()]);

  /** The button that shows the rest of a long list, or takes it back to its first five. */
  const moreButton = (el: HTMLElement) =>
    Array.from(section(el)!.querySelectorAll('button')).find((button) => button.textContent!.trim().startsWith('Show'));

  for (const page of pages) {
    it(`lists the memos linked to the record at ${page.address}`, async () => {
      await open(page);
      const request = await listRequest();
      expect(params(request)).toEqual({ ...page.record, page: '1', pageSize: '200' });
      answer(request, [
        memo('n1', 'When was Ana born?', { state: 'open', date: '1891' }),
        memo('n2', 'Searched the burials'),
        memo('n3', 'Who were the godparents?', { state: 'closed' }),
      ]);
      const el = await settle();
      expect(section(el)!.querySelector('h2')!.textContent!.trim()).toBe('Memos');
      expect(links(el)).toEqual([
        ['/memos/n1', 'When was Ana born?'],
        ['/memos/n2', 'Searched the burials'],
        ['/memos/n3', 'Who were the godparents?'],
      ]);
      const rows = Array.from(section(el)!.querySelectorAll('li'));
      expect(rows.map((row) => Array.from(row.querySelectorAll('ng-icon')).map((icon) => icon.getAttribute('name')))).toEqual([
        ['lucideCircleDot'],
        ['lucideDot'],
        ['lucideCircleCheck'],
      ]);
      expect(rows.map((row) => row.querySelector('.sr-only')?.textContent!.trim())).toEqual(['Open', undefined, 'Closed']);
      expect(rows.filter((row) => row.textContent!.includes('1891'))).toEqual([]);
      const rowLinks = rows.map((row) => row.querySelector('a')!);
      expect(rowLinks.map((a) => a.classList.contains('text-muted-foreground'))).toEqual([false, false, true]);
      expect(rowLinks.filter((a) => a.classList.contains('font-medium'))).toEqual([]);
      // The section sits outside the fieldsets, which a viewer's citation page disables.
      expect(section(el)!.closest('fieldset')).toBeNull();
    });

    it(`starts a memo linked to the record at ${page.address}`, async () => {
      await open(page);
      answer(await listRequest(), []);
      const el = await settle();
      findButton(section(el)!, 'Add')!.click();
      await dialogDrawn('app-memo-dialog');
      typeInto('#memo-title', 'Who was the godmother?');
      document.body.querySelector<HTMLButtonElement>('app-memo-dialog button[type="submit"]')!.click();
      const post = http.expectOne('/api/memos');
      expect(post.request.method).toBe('POST');
      expect(post.request.body).toEqual({ title: 'Who was the godmother?', text: null, date: null, state: null, links: [page.record] });
      post.flush({ id: 'n9' });
      await vi.waitFor(() => expect(TestBed.inject(Router).url).toBe('/memos/n9'));
    });

    it(`shows a viewer no Memos heading on ${page.address} when there are no memos`, async () => {
      await open(page, 'viewer');
      answer(await listRequest(), []);
      const el = await settle();
      expect(Array.from(el.querySelectorAll('h2')).map((h) => h.textContent!.trim())).not.toContain('Memos');
    });
  }

  it('reads every page of memos and hands the whole list on', async () => {
    await open(pages[0]);
    const firstRequest = await listRequest();
    let handedOn: MemoTableItem[] = [];
    harness.routeDebugElement!
      .query(By.css('app-linked-memos'))
      .componentInstance.loaded.subscribe((memos: MemoTableItem[]) => (handedOn = memos));
    const first = Array.from({ length: 200 }, (_, i) => memo(`n${i}`, `Memo ${i}`));
    answer(firstRequest, first, 201);
    const second = await listRequest();
    expect(params(second)).toEqual({ personId: 'p1', page: '2', pageSize: '200' });
    answer(second, [memo('last', 'The last one')], 201);
    let el = await settle();
    findButton(section(el)!, 'Show 196 more')!.click();
    el = await settle();
    expect(links(el).length).toBe(201);
    expect(links(el).at(-1)).toEqual(['/memos/last', 'The last one']);
    expect(handedOn.map((n) => n.id)).toEqual([...first.map((n) => n.id), 'last']);
  });

  it('lists open memos first, then those with no state, then closed ones, the newest first in each', async () => {
    await open(pages[0]);
    const request = await listRequest();
    let handedOn: MemoTableItem[] = [];
    harness.routeDebugElement!
      .query(By.css('app-linked-memos'))
      .componentInstance.loaded.subscribe((memos: MemoTableItem[]) => (handedOn = memos));
    answer(request, [
      memoItem('c2', { state: 'closed' }),
      memoItem('n2'),
      memoItem('o2', { state: 'open' }),
      memoItem('c1', { state: 'closed' }),
      memoItem('n1'),
      memoItem('o1', { state: 'open' }),
    ]);
    const el = await settle();
    expect(links(el).map(([href]) => href)).toEqual(['o2', 'o1', 'n2', 'n1', 'c2', 'c1'].map((id) => `/memos/${id}`));
    expect(handedOn.map((n) => n.id)).toEqual(['c2', 'n2', 'o2', 'c1', 'n1', 'o1']);
  });

  it('shows five memos and a button for the rest once there are seven', async () => {
    await open(pages[0]);
    const memos = Array.from({ length: 6 }, (_, i) => memoItem(`n${i}`));
    answer(await listRequest(), [...memos, memoItem('open', { state: 'open' })]);
    let el = await settle();
    expect(links(el).map(([href]) => href)).toEqual(['open', 'n0', 'n1', 'n2', 'n3'].map((id) => `/memos/${id}`));
    expect(section(el)!.querySelector('header span')!.textContent!.trim()).toBe('7');
    expect(moreButton(el)!.textContent!.trim()).toBe('Show 2 more');
    expect(moreButton(el)!.getAttribute('aria-expanded')).toBe('false');
    moreButton(el)!.click();
    el = await settle();
    expect(links(el).length).toBe(7);
    expect(moreButton(el)!.textContent!.trim()).toBe('Show fewer');
    expect(moreButton(el)!.getAttribute('aria-expanded')).toBe('true');
    moreButton(el)!.click();
    el = await settle();
    expect(links(el).length).toBe(5);
  });

  it('shows six memos whole', async () => {
    await open(pages[0]);
    answer(await listRequest(), Array.from({ length: 6 }, (_, i) => memoItem(`n${i}`)));
    const el = await settle();
    expect(links(el).length).toBe(6);
    expect(moreButton(el)).toBeUndefined();
  });

  it('stays expanded when the memos are read again, and starts at five for another record', async () => {
    const again = new Subject<void>();
    const fixture = TestBed.createComponent(LinkedMemos);
    fixture.componentRef.setInput('record', { personId: 'p1' });
    fixture.componentRef.setInput('again', again);
    const el = fixture.nativeElement as HTMLElement;
    const answerWith = async (count: number, prefix: string) => {
      fixture.detectChanges();
      answer(await listRequest(), Array.from({ length: count }, (_, i) => memoItem(`${prefix}${i}`)));
      await fixture.whenStable();
      fixture.detectChanges();
    };
    await answerWith(7, 'n');
    moreButton(el)!.click();
    fixture.detectChanges();
    expect(links(el).length).toBe(7);
    again.next();
    await answerWith(8, 'n');
    expect(links(el).length).toBe(8);
    fixture.componentRef.setInput('record', { personId: 'p2' });
    await answerWith(7, 'm');
    expect(links(el).map(([href]) => href)).toEqual(['m0', 'm1', 'm2', 'm3', 'm4'].map((id) => `/memos/${id}`));
    expect(moreButton(el)!.textContent!.trim()).toBe('Show 2 more');
  });

  it('says when the memos could not be loaded', async () => {
    await open(pages[1], 'viewer');
    (await listRequest()).flush({ message: 'no' }, { status: 500, statusText: 'Server Error' });
    const el = await settle();
    expect(section(el)!.textContent).toContain('Could not load the memos.');
  });

  it("loads the next record's memos and drops the late answer for the one before", async () => {
    await open(pages[0]);
    const late = await listRequest();
    const navigation = harness.navigateByUrl('/persons/p2');
    (await pendingRequest(http, '/api/persons/p2')).flush(person('p2'));
    await navigation;
    await settle();
    const next = await listRequest();
    expect(params(next)).toEqual({ personId: 'p2', page: '1', pageSize: '200' });
    expect(late.cancelled).toBe(true);
    answer(next, [memo('n2', 'About the second person')]);
    const el = await settle();
    expect(links(el)).toEqual([['/memos/n2', 'About the second person']]);
  });
});
