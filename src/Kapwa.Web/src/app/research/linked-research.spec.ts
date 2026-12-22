import '../testing/layout';
import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, TestRequest, provideHttpClientTesting } from '@angular/common/http/testing';
import { By } from '@angular/platform-browser';
import { Router, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { routes } from '../app.routes';
import { CitationView, PersonView, RepositoryPageView, ResearchNoteTableItem, SourcePageView } from '../core/models';
import { clearOverlays, dialogDrawn, findButton, typeInto } from '../testing/dialog';
import { openRequest, pendingRequest } from '../testing/http';
import { researchNoteItem } from '../testing/research-note';

const listUrl = '/api/research-notes/list';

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

/** Each page that lists research notes, with the request for its record and the ID it filters and links by. */
const pages = [
  { address: '/persons/p1', url: '/api/persons/p1', body: person(), record: { personId: 'p1' } },
  { address: '/sources/s1', url: '/api/sources/s1', body: source, record: { sourceId: 's1' } },
  { address: '/repositories/r1', url: '/api/repositories/r1', body: repository, record: { repositoryId: 'r1' } },
  { address: '/citations/c1', url: '/api/citations/c1', body: citation, record: { citationId: 'c1' } },
];

type Page = (typeof pages)[number];

const note = (id: string, title: string, overrides: Partial<ResearchNoteTableItem> = {}) => researchNoteItem(id, { untrusted: { title }, ...overrides });

describe('LinkedResearch', () => {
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

  function answer(request: TestRequest, results: ResearchNoteTableItem[], total = results.length): void {
    request.flush({ results, total, page: Number(request.request.params.get('page')), pageSize: 200 });
  }

  const params = (request: TestRequest) =>
    Object.fromEntries(request.request.params.keys().map((key) => [key, request.request.params.get(key)]));

  const section = (el: HTMLElement) => el.querySelector<HTMLElement>('section.research');

  const links = (el: HTMLElement) =>
    Array.from(section(el)!.querySelectorAll('li a')).map((a) => [a.getAttribute('href'), a.textContent!.trim()]);

  for (const page of pages) {
    it(`lists the notes linked to the record at ${page.address}`, async () => {
      await open(page);
      const request = await listRequest();
      expect(params(request)).toEqual({ ...page.record, page: '1', pageSize: '200' });
      answer(request, [note('n1', 'When was Ana born?', { state: 'open', date: '1891' }), note('n2', 'Searched the burials')]);
      const el = await settle();
      expect(section(el)!.querySelector('h2')!.textContent!.trim()).toBe('Research');
      expect(links(el)).toEqual([
        ['/research/n1', 'When was Ana born?'],
        ['/research/n2', 'Searched the burials'],
      ]);
      const first = section(el)!.querySelector('li')!;
      expect(first.textContent).toContain('Open');
      expect(first.textContent).toContain('1891');
      // The section sits outside the fieldsets, which a viewer's citation page disables.
      expect(section(el)!.closest('fieldset')).toBeNull();
    });

    it(`starts a note linked to the record at ${page.address}`, async () => {
      await open(page);
      answer(await listRequest(), []);
      const el = await settle();
      findButton(section(el)!, 'Add')!.click();
      await dialogDrawn('app-research-note-dialog');
      typeInto('#research-note-title', 'Who was the godmother?');
      document.body.querySelector<HTMLButtonElement>('app-research-note-dialog button[type="submit"]')!.click();
      const post = http.expectOne('/api/research-notes');
      expect(post.request.method).toBe('POST');
      expect(post.request.body).toEqual({ title: 'Who was the godmother?', text: null, date: null, state: null, links: [page.record] });
      post.flush({ id: 'n9' });
      // A write makes the session be read again before the next page is opened.
      await answerSession();
      await vi.waitFor(() => expect(TestBed.inject(Router).url).toBe('/research/n9'));
    });

    it(`shows a viewer no Research heading on ${page.address} when there are no notes`, async () => {
      await open(page, 'viewer');
      answer(await listRequest(), []);
      const el = await settle();
      expect(Array.from(el.querySelectorAll('h2')).map((h) => h.textContent!.trim())).not.toContain('Research');
    });
  }

  it('reads every page of notes and hands the whole list on', async () => {
    await open(pages[0]);
    const firstRequest = await listRequest();
    let handedOn: ResearchNoteTableItem[] = [];
    harness.routeDebugElement!
      .query(By.css('app-linked-research'))
      .componentInstance.loaded.subscribe((notes: ResearchNoteTableItem[]) => (handedOn = notes));
    const first = Array.from({ length: 200 }, (_, i) => note(`n${i}`, `Note ${i}`));
    answer(firstRequest, first, 201);
    const second = await listRequest();
    expect(params(second)).toEqual({ personId: 'p1', page: '2', pageSize: '200' });
    answer(second, [note('last', 'The last one')], 201);
    const el = await settle();
    expect(links(el).length).toBe(201);
    expect(links(el).at(-1)).toEqual(['/research/last', 'The last one']);
    expect(handedOn.map((n) => n.id)).toEqual([...first.map((n) => n.id), 'last']);
  });

  it('says when the notes could not be loaded', async () => {
    await open(pages[1], 'viewer');
    (await listRequest()).flush({ message: 'no' }, { status: 500, statusText: 'Server Error' });
    const el = await settle();
    expect(section(el)!.textContent).toContain('Could not load the research notes.');
  });

  it("loads the next record's notes and drops the late answer for the one before", async () => {
    await open(pages[0]);
    const late = await listRequest();
    const navigation = harness.navigateByUrl('/persons/p2');
    await answerSession();
    (await pendingRequest(http, '/api/persons/p2')).flush(person('p2'));
    await navigation;
    await settle();
    const next = await listRequest();
    expect(params(next)).toEqual({ personId: 'p2', page: '1', pageSize: '200' });
    expect(late.cancelled).toBe(true);
    answer(next, [note('n2', 'About the second person')]);
    const el = await settle();
    expect(links(el)).toEqual([['/research/n2', 'About the second person']]);
  });
});
