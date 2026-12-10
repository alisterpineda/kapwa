import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { SourcePage } from './source.page';
import { CitationListItem, SourcePageView } from '../core/models';
import { PageNames } from '../core/page-names';
import { dialogDrawn, findButton, noContent, typeInto } from '../testing/dialog';
import { answerRepositorySearch, pendingRequest } from '../testing/http';

const url = '/api/sources/s1';

function citation(id: string, locator: Partial<CitationListItem['untrusted']>, names: string[] = []): CitationListItem {
  return {
    citationId: id,
    sourceId: 's1',
    createdAt: '2026-01-01T00:00:00Z',
    date: null,
    personIds: [],
    untrusted: { sourceTitle: 'Maribojoc baptisms', locator: null, names, ...locator },
  };
}

function source(overrides: Partial<SourcePageView> = {}): SourcePageView {
  return {
    id: 's1',
    version: 1,
    untrusted: { title: 'Maribojoc baptisms', notes: 'Bound volume', dateAsWritten: null },
    holdings: [{ id: 'h1', repositoryId: 'r1', untrusted: { repositoryName: 'Diocese of Tagbilaran', note: 'Shelf 4', url: null } }],
    citations: [
      citation('c9', { locator: 'f. 10, no. 12' }, ['Ana Reyes', 'Jose Reyes']),
      citation('c2', {}),
      citation('c5', { locator: 'f. 9, no. 3' }),
    ],
    ...overrides,
  };
}

describe('SourcePage', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([{ path: 'sources/:sourceId', component: SourcePage }])],
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    document.body.querySelectorAll('.cdk-overlay-container').forEach((c) => (c.innerHTML = ''));
  });

  async function open(body: SourcePageView | null): Promise<HTMLElement> {
    const harness = await RouterTestingHarness.create('/sources/s1');
    const request = await pendingRequest(http, url);
    if (body) {
      request.flush(body);
    } else {
      request.flush({ code: 'source_not_found', message: 'no' }, { status: 404, statusText: 'Not Found' });
    }
    await harness.fixture.whenStable();
    harness.detectChanges();
    return harness.routeNativeElement as HTMLElement;
  }

  it('shows a source with its notes and citations in the order given', async () => {
    const el = await open(source());
    expect(el.querySelector('h1')!.textContent).toContain('Maribojoc baptisms');
    expect(el.querySelector('.notes')!.textContent).toContain('Bound volume');
    expect(el.textContent).toContain('3 citations');
    const links = Array.from(el.querySelectorAll('.citations a'));
    expect(links.map((a) => a.getAttribute('href'))).toEqual(['/citations/c9', '/citations/c2', '/citations/c5']);
    expect(links.map((a) => a.textContent!.trim())).toEqual(['f. 10, no. 12', 'No locator', 'f. 9, no. 3']);
    expect(el.querySelector('.citations li .names')!.textContent!.trim()).toBe('Ana Reyes, Jose Reyes');
  });

  it('leaves out the notes a source does not have, and says when it has no citations', async () => {
    const el = await open(source({ untrusted: { title: 'Maribojoc baptisms', notes: null, dateAsWritten: null }, holdings: [], citations: [] }));
    expect(el.querySelector('.holdings')).toBeNull();
    expect(el.querySelector('.notes')).toBeNull();
    expect(el.textContent).toContain('No citations.');
  });

  it('lists the holdings under Held at, each linking to its repository', async () => {
    const el = await open(
      source({
        holdings: [
          { id: 'h1', repositoryId: 'r1', untrusted: { repositoryName: 'FamilySearch', note: 'film 1', url: null } },
          { id: 'h2', repositoryId: 'r2', untrusted: { repositoryName: 'Parish archive', note: null, url: null } },
        ],
      }),
    );
    const section = el.querySelector('.holdings')!;
    expect(section.querySelector('h2')!.textContent!.trim()).toBe('Held at');
    const links = Array.from(section.querySelectorAll('a'));
    expect(links.map((a) => a.getAttribute('href'))).toEqual(['/repositories/r1', '/repositories/r2']);
    expect(links.map((a) => a.textContent!.trim())).toEqual(['FamilySearch', 'Parish archive']);
    const items = section.querySelectorAll('li');
    expect(items[0].querySelector('.note')!.textContent!.trim()).toBe('film 1');
    expect(items[1].querySelector('.note')).toBeNull();
  });

  it('shows no Held at heading for a source with no holdings', async () => {
    const el = await open(source({ holdings: [] }));
    expect(el.querySelector('.holdings')).toBeNull();
    expect(el.textContent).not.toContain('Held at');
  });

  it('says when the source does not exist', async () => {
    const el = await open(null);
    expect(el.textContent).toContain('No such source.');
  });

  it('names the source in the trail', async () => {
    await open(source());
    TestBed.tick();
    expect(TestBed.inject(PageNames).of('s1')).toBe('Maribojoc baptisms');
  });

  it('edits the title and notes and shows them once saved', async () => {
    const el = await open(source());
    findButton(el, 'Edit')!.click();
    await dialogDrawn('app-source-dialog');
    expect(document.body.querySelector<HTMLInputElement>('#source-title')!.value).toBe('Maribojoc baptisms');
    typeInto('#source-title', 'Maribojoc burials');
    document.body.querySelector<HTMLButtonElement>('app-source-dialog button[type="submit"]')!.click();
    const put = http.expectOne(url);
    expect(put.request.method).toBe('PUT');
    expect(put.request.body).toEqual({
      title: 'Maribojoc burials',
      notes: 'Bound volume',
      dateAsWritten: null,
      date: null,
      holdings: [{ repositoryName: 'Diocese of Tagbilaran', note: 'Shelf 4', url: null }],
    });
    put.flush(null, noContent);
    (await pendingRequest(http, url)).flush(source({ untrusted: { title: 'Maribojoc burials', notes: 'Bound volume', dateAsWritten: null } }));
    await vi.waitFor(() => {
      TestBed.tick();
      expect(el.querySelector('h1')!.textContent).toContain('Maribojoc burials');
    });
  });

  it("shows a source's date and edits it", async () => {
    const span = { normalized: 'bet 1915-12-01 and 1918-10-31', sortDate: '1915-12-01', sortDateEnd: '1918-10-31', qualifier: 'between', calendar: 'gregorian' };
    const el = await open(source({ date: span, untrusted: { title: 'Maribojoc baptisms', notes: 'Bound volume', dateAsWritten: 'Dec 1915 to Oct 1918' } }));
    expect(el.querySelector('p.source-date')!.textContent!.trim()).toBe('Dated between 1 December 1915 and 31 October 1918');

    findButton(el, 'Edit')!.click();
    await dialogDrawn('app-source-dialog');
    expect(document.body.querySelector('app-source-dialog [data-date-qualifier]')!.textContent!.trim()).toBe('Between');
    expect(document.body.querySelector<HTMLInputElement>('#source-date')!.value).toBe('1915-12-01');
    expect(document.body.querySelector<HTMLInputElement>('app-source-dialog [data-date-end]')!.value).toBe('1918-10-31');
    expect(document.body.querySelector<HTMLInputElement>('#source-date-as-written')!.value).toBe('Dec 1915 to Oct 1918');
    document.body.querySelector<HTMLButtonElement>('app-source-dialog [data-date-qualifier]')!.click();
    TestBed.tick();
    Array.from(document.body.querySelectorAll<HTMLButtonElement>('[hlmDropdownMenuItem]'))
      .find((b) => b.textContent?.includes('Exact'))!
      .click();
    TestBed.tick();
    typeInto('#source-date', '1903');
    document.body.querySelector<HTMLButtonElement>('app-source-dialog button[type="submit"]')!.click();
    const first = http.expectOne(url);
    expect(first.request.method).toBe('PUT');
    expect(first.request.body.date).toBe('1903');
    expect(first.request.body.dateAsWritten).toBe('Dec 1915 to Oct 1918');
    first.flush(null, noContent);
    (await pendingRequest(http, url)).flush(source());
    await vi.waitFor(() => {
      TestBed.tick();
      expect(el.querySelector('.source-date')).toBeNull();
    });

    findButton(el, 'Edit')!.click();
    await vi.waitFor(() => expect(document.body.querySelectorAll('app-source-dialog').length).toBe(1));
    await dialogDrawn('app-source-dialog');
    typeInto('#source-date', 'sometime');
    document.body.querySelector<HTMLButtonElement>('app-source-dialog button[type="submit"]')!.click();
    http.expectNone(url);
    TestBed.tick();
    expect(document.body.querySelector('app-source-dialog')!.textContent).toContain('Use a date like');

    typeInto('#source-date', '');
    typeInto('#source-date-as-written', '');
    document.body.querySelector<HTMLButtonElement>('app-source-dialog button[type="submit"]')!.click();
    const second = http.expectOne(url);
    expect(second.request.body.date).toBeNull();
    expect(second.request.body.dateAsWritten).toBeNull();
    second.flush(null, noContent);
    await pendingRequest(http, url);
  });

  function dialogBoxes(): HTMLInputElement[] {
    return Array.from(document.body.querySelectorAll<HTMLInputElement>('app-source-dialog input[role="combobox"]'));
  }

  function typeIntoBox(box: HTMLInputElement, text: string): void {
    box.value = text;
    box.dispatchEvent(new Event('input'));
    TestBed.tick();
  }

  function option(index: number): HTMLElement {
    return document.body.querySelectorAll<HTMLElement>('app-source-dialog [role="option"]')[index];
  }

  it('edits the holdings: changes a note, removes one, adds a stored repository and a new one', async () => {
    const el = await open(
      source({
        holdings: [
          { id: 'h1', repositoryId: 'r1', untrusted: { repositoryName: 'Parish', note: 'original', url: null } },
          { id: 'h2', repositoryId: 'r2', untrusted: { repositoryName: 'Old film', note: null, url: null } },
        ],
      }),
    );
    findButton(el, 'Edit')!.click();
    await dialogDrawn('app-source-dialog');
    const dialog = document.body.querySelector('app-source-dialog')!;
    expect(dialogBoxes().map((b) => b.value)).toEqual(['Parish', 'Old film']);

    typeInto('app-holding-rows input[id^="holding-note-"]', 'original, seen 2026');
    TestBed.tick();
    Array.from(dialog.querySelectorAll<HTMLButtonElement>('button')).filter((b) => b.textContent?.trim() === 'Remove')[1].click();
    TestBed.tick();
    expect(dialogBoxes().map((b) => b.value)).toEqual(['Parish']);
    expect(document.body.querySelector<HTMLInputElement>('app-holding-rows input[id^="holding-note-"]')!.value).toBe('original, seen 2026');

    findButton(dialog, 'Add repository')!.click();
    TestBed.tick();
    typeIntoBox(dialogBoxes()[1], 'Family');
    await answerRepositorySearch(http, 'Family', ['FamilySearch']);
    TestBed.tick();
    option(0).click();
    TestBed.tick();

    findButton(dialog, 'Add repository')!.click();
    TestBed.tick();
    typeIntoBox(dialogBoxes()[2], 'Diocese');
    await answerRepositorySearch(http, 'Diocese', []);
    TestBed.tick();
    const options = document.body.querySelectorAll<HTMLElement>('app-source-dialog [role="option"]');
    options[options.length - 1].click();
    TestBed.tick();

    document.body.querySelector<HTMLButtonElement>('app-source-dialog button[type="submit"]')!.click();
    const put = http.expectOne(url);
    expect(put.request.method).toBe('PUT');
    expect(put.request.body).toEqual({
      title: 'Maribojoc baptisms',
      notes: 'Bound volume',
      dateAsWritten: null,
      date: null,
      holdings: [
        { repositoryName: 'Parish', note: 'original, seen 2026', url: null },
        { repositoryName: 'FamilySearch', note: null, url: null },
        { repositoryName: 'Diocese', note: null, url: null },
      ],
    });
    put.flush(null, noContent);
    (await pendingRequest(http, url)).flush(source());
  });

  it("edits a holding's link and sends back the links it did not touch", async () => {
    const parish = { id: 'h1', repositoryId: 'r1', untrusted: { repositoryName: 'Parish', note: null, url: 'https://example.org/parish' } };
    const el = await open(
      source({ holdings: [parish, { id: 'h2', repositoryId: 'r2', untrusted: { repositoryName: 'FamilySearch', note: null, url: null } }] }),
    );
    findButton(el, 'Edit')!.click();
    await dialogDrawn('app-source-dialog');
    const links = () => Array.from(document.body.querySelectorAll<HTMLInputElement>('app-holding-rows input[id^="holding-url-"]'));
    expect(links().map((box) => box.value)).toEqual(['https://example.org/parish', '']);
    typeInto(`#${links()[1].id}`, 'https://example.org/fs');
    TestBed.tick();
    document.body.querySelector<HTMLButtonElement>('app-source-dialog button[type="submit"]')!.click();
    const first = http.expectOne(url);
    expect(first.request.body.holdings).toEqual([
      { repositoryName: 'Parish', note: null, url: 'https://example.org/parish' },
      { repositoryName: 'FamilySearch', note: null, url: 'https://example.org/fs' },
    ]);
    first.flush(null, noContent);
    (await pendingRequest(http, url)).flush(
      source({
        holdings: [parish, { id: 'h2', repositoryId: 'r2', untrusted: { repositoryName: 'FamilySearch', note: null, url: 'https://example.org/fs' } }],
      }),
    );
    await vi.waitFor(() => expect(document.body.querySelectorAll('app-source-dialog').length).toBe(0));
    TestBed.tick();

    findButton(el, 'Edit')!.click();
    await dialogDrawn('app-source-dialog');
    typeInto(`#${links()[0].id}`, '');
    TestBed.tick();
    document.body.querySelector<HTMLButtonElement>('app-source-dialog button[type="submit"]')!.click();
    const second = http.expectOne(url);
    expect(second.request.body.holdings).toEqual([
      { repositoryName: 'Parish', note: null, url: null },
      { repositoryName: 'FamilySearch', note: null, url: 'https://example.org/fs' },
    ]);
    second.flush(null, noContent);
    await pendingRequest(http, url);
  });

  it("shows a holding's link, and plain text for one that is not a web address", async () => {
    const el = await open(
      source({
        holdings: [
          { id: 'h1', repositoryId: 'r1', untrusted: { repositoryName: 'FamilySearch', note: null, url: 'https://example.org/catalog/1' } },
          { id: 'h2', repositoryId: 'r2', untrusted: { repositoryName: 'Parish archive', note: null, url: 'javascript:alert(1)' } },
          { id: 'h3', repositoryId: 'r3', untrusted: { repositoryName: 'Diocese', note: null, url: null } },
        ],
      }),
    );
    const items = el.querySelectorAll('.holdings li');
    const anchors = items[0].querySelectorAll('a');
    expect(anchors.length).toBe(2);
    expect(anchors[1].getAttribute('href')).toBe('https://example.org/catalog/1');
    expect(anchors[1].getAttribute('target')).toBe('_blank');
    expect(anchors[1].getAttribute('rel')).toBe('noopener noreferrer');
    expect(items[1].querySelectorAll('a').length).toBe(1);
    expect(items[1].querySelector('app-web-link')!.textContent).toContain('javascript:alert(1)');
    expect(items[2].querySelector('app-web-link')).toBeNull();
  });

  it('a holding typed but not chosen is not saved', async () => {
    const el = await open(source());
    findButton(el, 'Edit')!.click();
    await dialogDrawn('app-source-dialog');
    const dialog = document.body.querySelector('app-source-dialog')!;
    findButton(dialog, 'Add repository')!.click();
    TestBed.tick();
    typeIntoBox(dialogBoxes()[1], 'Parish archive');
    http.match((r) => r.url === '/api/search');
    document.body.querySelector<HTMLButtonElement>('app-source-dialog button[type="submit"]')!.click();
    TestBed.tick();
    http.expectNone(url);
    expect(dialog.textContent).toContain('Choose a repository or add a new one.');
  });
});
