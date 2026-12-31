import '../testing/layout';
import { TestBed } from '@angular/core/testing';
import { HttpEventType, provideHttpClient } from '@angular/common/http';
import { HttpTestingController, TestRequest, provideHttpClientTesting } from '@angular/common/http/testing';
import { Component } from '@angular/core';
import { Router, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { SourcePage } from './source.page';
import { CitationListItem, MediaView, SourcePageView, IssueView } from '../core/models';
import { PageNames } from '../core/page-names';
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
import { signInAs } from '../testing/session';
import { SessionService } from '../core/session.service';
import { answerLinkedMemos } from '../testing/memo';
import { Toasts } from '../core/toasts';
import { loadOnTryAgain } from '../testing/failed-load';
import { answerRepositorySearch, pendingRequest } from '../testing/http';
import { expectKeptRecordPage } from '../testing/kept-records';
import { missingRecordNotice } from '../testing/missing-record';

const url = '/api/sources/s1';

function citation(id: string, locator: Partial<CitationListItem['untrusted']>, names: string[] = []): CitationListItem {
  return {
    citationId: id,
    sourceId: 's1',
    createdAt: '2026-01-01T00:00:00Z',
    isPrivate: false,
    date: null,
    personIds: [],
    untrusted: { sourceTitle: 'Maribojoc baptisms', locator: null, names, ...locator },
  };
}

function source(overrides: Partial<SourcePageView> = {}): SourcePageView {
  return {
    id: 's1',
    version: 1,
    isPrivate: false,
    untrusted: { title: 'Maribojoc baptisms', notes: 'Bound volume' },
    holdings: [{ id: 'h1', repositoryId: 'r1', untrusted: { repositoryName: 'Diocese of Tagbilaran', note: 'Shelf 4', url: null } }],
    files: [],
    citations: [
      citation('c9', { locator: 'f. 10, no. 12' }, ['Ana Reyes', 'Jose Reyes']),
      citation('c2', {}),
      citation('c5', { locator: 'f. 9, no. 3' }),
    ],
    ...overrides,
  };
}

@Component({ template: 'Sources list' })
class SourcesStub {}

describe('SourcePage', () => {
  let http: HttpTestingController;

  function setUp(): void {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([{ path: 'sources/:sourceId', component: SourcePage }, { path: 'sources', component: SourcesStub }])],
    });
    hostConfirmations();
    http = TestBed.inject(HttpTestingController);
    signInAs('editor');
  }

  beforeEach(setUp);

  afterEach(() => {
    document.body.querySelectorAll('.cdk-overlay-container').forEach((c) => (c.innerHTML = ''));
  });

  /** The page's read of the issues that show on the record, from the last `open`. */
  let issuesRead: TestRequest;

  async function open(body: SourcePageView | null, issues: IssueView[] = []): Promise<HTMLElement> {
    const harness = await RouterTestingHarness.create('/sources/s1');
    const request = await pendingRequest(http, url);
    if (body) {
      request.flush(body);
    } else {
      request.flush({ code: 'source_not_found', message: 'no' }, { status: 404, statusText: 'Not Found' });
    }
    await harness.fixture.whenStable();
    harness.detectChanges();
    if (body) {
      await answerLinkedMemos(http);
      await harness.fixture.whenStable();
      harness.detectChanges();
    }
    if (body && TestBed.inject(SessionService).canEdit()) {
      issuesRead = await answerRecordIssues(http, issues);
      await harness.fixture.whenStable();
      harness.detectChanges();
    }
    return harness.routeNativeElement as HTMLElement;
  }

  it('shows the issues of the record', async () => {
    const issue = issueView('a', { ...namingPeople(['Ana Cruz'], { type: 'source', id: 's1' }), kind: 'living_name_in_text', detail: 'title' });
    const el = await open(source(), [issue]);

    expectRecordIssues(issuesRead, { type: 'source', id: 's1' }, el.querySelector('header + app-issue-notice'), 'Title names a living person: Ana Cruz');
  });

  it('says it was opened, and offers a pin before its other buttons', async () => {
    const el = await open(source());
    expectKeptRecordPage(http, el, { type: 'source', id: 's1' }, source().untrusted.title);
  });

  it('shows a viewer the source with no Edit, Add files or file row menu', async () => {
    signInAs('viewer');
    const el = await open(withFiles([fileView('m1', 'Page2.pdf', 'application/pdf', 10)]));
    expect(el.querySelector('h1')).not.toBeNull();
    expect(el.querySelector('.file')).not.toBeNull();
    expect(findButton(el, 'Edit')).toBeUndefined();
    expect(findButton(el, 'Add files')).toBeUndefined();
    expect(el.querySelector('button.row-menu')).toBeNull();
  });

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

  it('shows a Private badge on a private source and on its private citations', async () => {
    const badges = (el: HTMLElement) => ({
      heading: el.querySelector('header [hlmBadge]')?.textContent?.trim() ?? null,
      rows: Array.from(el.querySelectorAll('.citations li')).map((li) => li.querySelector('[hlmBadge]')?.textContent?.trim() ?? null),
    });
    const citations = (first: boolean, second: boolean) => [
      { ...citation('c1', { locator: 'f. 1' }), isPrivate: first },
      { ...citation('c2', { locator: 'f. 2' }), isPrivate: second },
    ];
    expect(badges(await open(source({ isPrivate: true, citations: citations(true, true) })))).toEqual({ heading: 'Private', rows: ['Private', 'Private'] });
    TestBed.resetTestingModule();
    setUp();
    expect(badges(await open(source({ citations: citations(true, false) })))).toEqual({ heading: null, rows: ['Private', null] });
    TestBed.resetTestingModule();
    setUp();
    expect(badges(await open(source({ citations: citations(false, false) })))).toEqual({ heading: null, rows: [null, null] });
  });

  it('leaves out the notes a source does not have, and says when it has no citations', async () => {
    signInAs('viewer');
    const el = await open(source({ untrusted: { title: 'Maribojoc baptisms', notes: null }, holdings: [], citations: [] }));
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

  it('shows a viewer no Held at heading for a source with no holdings', async () => {
    signInAs('viewer');
    const el = await open(source({ holdings: [] }));
    expect(el.querySelector('.holdings')).toBeNull();
    expect(el.textContent).not.toContain('Held at');
  });

  it('shows an editor Held at with Add for a source with no holdings', async () => {
    const el = await open(source({ holdings: [] }));
    const section = el.querySelector('.holdings')!;
    expect(section.querySelector('h2')!.textContent!.trim()).toBe('Held at');
    expect(section.textContent).toContain('No repositories yet.');
    expect(findButton(section, 'Add')).toBeDefined();
  });

  it('loads the source when Try again is pressed after a failure', async () => {
    const harness = await RouterTestingHarness.create('/sources/s1');
    const el = await loadOnTryAgain(harness, http, url, source());
    expect(el.querySelector('h1')?.textContent).toContain('Maribojoc baptisms');
  });

  it('says when the source does not exist', async () => {
    const el = await open(null);
    expect(missingRecordNotice(el)).toEqual({
      heading: 'No such source',
      words: 'It may have been deleted.',
      link: ['See all sources', '/sources'],
    });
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
    expect(put.request.body).toEqual({ title: 'Maribojoc burials', notes: 'Bound volume', date: null });
    expect(document.body.querySelector('app-source-dialog input[role="combobox"]')).toBeNull();
    expect(document.body.querySelector('#source-date-as-written')).toBeNull();
    put.flush(null, noContent);
    (await pendingRequest(http, url)).flush(source({ untrusted: { title: 'Maribojoc burials', notes: 'Bound volume' } }));
    await vi.waitFor(() => {
      TestBed.tick();
      expect(el.querySelector('h1')!.textContent).toContain('Maribojoc burials');
    });
  });

  it('says whether a source is private only when the switch was turned', async () => {
    const el = await open(source({ isPrivate: true }));
    const privacy = () => document.body.querySelector<HTMLButtonElement>('app-source-dialog button[role="switch"]')!;
    const save = () => document.body.querySelector<HTMLButtonElement>('app-source-dialog button[type="submit"]')!.click();
    findButton(el, 'Edit')!.click();
    await dialogDrawn('app-source-dialog');
    expect(privacy().getAttribute('aria-checked')).toBe('true');
    expect(document.body.querySelector('app-source-dialog')!.textContent).toContain('Only viewers, editors and admins see it, its citations and its files.');
    typeInto('#source-notes', 'Rebound');
    save();
    const kept = http.expectOne(url);
    expect(kept.request.body).not.toHaveProperty('isPrivate');
    kept.flush(null, noContent);
    (await pendingRequest(http, url)).flush(source({ isPrivate: true }));
    await vi.waitFor(() => expect(document.body.querySelector('app-source-dialog')).toBeNull());

    findButton(el, 'Edit')!.click();
    await dialogDrawn('app-source-dialog');
    privacy().click();
    TestBed.tick();
    save();
    const off = http.expectOne(url);
    expect(off.request.body.isPrivate).toBe(false);
    off.flush(null, noContent);
    (await pendingRequest(http, url)).flush(source());
  });

  it("shows a source's date and edits it", async () => {
    const span = { normalized: 'bet 1915-12-01 and 1918-10-31', sortDate: '1915-12-01', sortDateEnd: '1918-10-31', qualifier: 'between', calendar: 'gregorian' };
    const el = await open(source({ date: span, untrusted: { title: 'Maribojoc baptisms', notes: 'Bound volume' } }));
    expect(el.querySelector('p.source-date')!.textContent!.trim()).toBe('Dated between 1 December 1915 and 31 October 1918');

    findButton(el, 'Edit')!.click();
    await dialogDrawn('app-source-dialog');
    expect(document.body.querySelector('app-source-dialog [data-date-qualifier]')!.textContent!.trim()).toBe('Between');
    expect(document.body.querySelector<HTMLInputElement>('#source-date')!.value).toBe('1915-12-01');
    expect(document.body.querySelector<HTMLInputElement>('app-source-dialog [data-date-end]')!.value).toBe('1918-10-31');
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
    document.body.querySelector<HTMLButtonElement>('app-source-dialog button[type="submit"]')!.click();
    const second = http.expectOne(url);
    expect(second.request.body.date).toBeNull();
    second.flush(null, noContent);
    await pendingRequest(http, url);
  });

  function holdingRow(el: HTMLElement, name: string): HTMLElement {
    return Array.from(el.querySelectorAll<HTMLElement>('.holdings li')).find((li) => li.querySelector('a')?.textContent?.trim() === name)!;
  }

  it('deletes a source with no citations or files and opens the list, saying in a toast why one is refused', async () => {
    const shown = vi.spyOn(TestBed.inject(Toasts), 'error').mockImplementation(() => undefined);
    const el = await open(source({ citations: [] }));
    const askAndConfirm = async () => {
      menuItem(el.querySelector('header')!, 'Delete source')!.click();
      await dialogDrawn(confirmDialog);
      expect(document.body.querySelector(confirmDialog)!.textContent).toContain('Delete Maribojoc baptisms? It has no citations or files.');
      findButton(document.body.querySelector(confirmDialog)!, 'Delete')!.click();
      const request = await pendingRequest(http, url);
      expect(request.request.method).toBe('DELETE');
      return request;
    };

    (await askAndConfirm()).flush({ code: 'record_in_use', message: 'The source still has citations or files.' }, { status: 400, statusText: 'Bad Request' });
    expect(shown).toHaveBeenCalledWith('Could not delete the source', 'The source still has citations or files.');
    expect(TestBed.inject(Router).url).toBe('/sources/s1');
    await vi.waitFor(() => expect(document.body.querySelector(confirmDialog)).toBeNull());

    (await askAndConfirm()).flush(null, noContent);
    await vi.waitFor(() => expect(TestBed.inject(Router).url).toBe('/sources'));
  });

  it('disables Delete in the menu while the source has a citation or a file', async () => {
    const el = await open({ ...withFiles([fileView('m1', 'Page2.pdf', 'application/pdf', 10)]), citations: [] });
    const remove = openRowMenu(el.querySelector('header')!).find((b) => b.textContent!.includes('Delete source'))!;
    expect(remove.disabled).toBe(true);
    expect(remove.querySelector('.in-use')!.textContent).toContain('Move or remove its citations and files first.');
  });

  it('adds a holding at a stored repository, and one at a new repository', async () => {
    const el = await open(source());
    findButton(el.querySelector('.holdings')!, 'Add')!.click();
    await dialogDrawn('app-holding-dialog');
    const box = document.body.querySelector<HTMLInputElement>('app-holding-dialog input[role="combobox"]')!;
    box.value = 'Family';
    box.dispatchEvent(new Event('input'));
    TestBed.tick();
    await answerRepositorySearch(http, 'Family', ['FamilySearch']);
    TestBed.tick();
    document.body.querySelectorAll<HTMLElement>('[role="option"]')[0].click();
    TestBed.tick();
    typeInto('#holding-note', 'Microfilm 007768845, item 2');
    typeInto('#holding-url', 'https://www.familysearch.org/search/catalog/1');
    document.body.querySelector<HTMLButtonElement>('app-holding-dialog button[type="submit"]')!.click();
    const post = http.expectOne('/api/sources/s1/holdings');
    expect(post.request.method).toBe('POST');
    expect(post.request.body).toEqual({ repositoryName: 'FamilySearch', note: 'Microfilm 007768845, item 2', url: 'https://www.familysearch.org/search/catalog/1' });
    post.flush({ id: 'h9' });
    (await pendingRequest(http, url)).flush(source());
    await vi.waitFor(() => expect(document.body.querySelectorAll('app-holding-dialog').length).toBe(0));

    findButton(el.querySelector('.holdings')!, 'Add')!.click();
    await dialogDrawn('app-holding-dialog');
    const again = document.body.querySelector<HTMLInputElement>('app-holding-dialog input[role="combobox"]')!;
    again.value = 'Maribojoc parish';
    again.dispatchEvent(new Event('input'));
    TestBed.tick();
    await answerRepositorySearch(http, 'Maribojoc parish', []);
    TestBed.tick();
    const options = document.body.querySelectorAll<HTMLElement>('[role="option"]');
    options[options.length - 1].click();
    TestBed.tick();
    document.body.querySelector<HTMLButtonElement>('app-holding-dialog button[type="submit"]')!.click();
    const second = http.expectOne('/api/sources/s1/holdings');
    expect(second.request.body).toEqual({ repositoryName: 'Maribojoc parish', note: null, url: null });
    second.flush({ id: 'h10' });
    await pendingRequest(http, url);
  });

  it('refuses to add a holding until a repository is chosen', async () => {
    const el = await open(source());
    findButton(el.querySelector('.holdings')!, 'Add')!.click();
    await dialogDrawn('app-holding-dialog');
    document.body.querySelector<HTMLButtonElement>('app-holding-dialog button[type="submit"]')!.click();
    TestBed.tick();
    http.expectNone('/api/sources/s1/holdings');
    expect(document.body.querySelector('app-holding-dialog [role="alert"]')!.textContent).toContain('Choose a repository or add a new one.');
  });

  it("edits a holding's note and link from its menu, keeping its repository", async () => {
    const parish = { id: 'h1', repositoryId: 'r1', untrusted: { repositoryName: 'Parish', note: 'original', url: 'https://example.org/parish' } };
    const el = await open(source({ holdings: [parish] }));
    menuItem(holdingRow(el, 'Parish'), 'Edit')!.click();
    await dialogDrawn('app-holding-dialog');
    const dialog = document.body.querySelector('app-holding-dialog')!;
    expect(dialog.querySelector('.holding-repository')!.textContent!.trim()).toBe('Parish');
    expect(dialog.querySelector('input[role="combobox"]')).toBeNull();
    expect(document.body.querySelector<HTMLInputElement>('#holding-note')!.value).toBe('original');
    typeInto('#holding-note', 'original, seen 2026');
    typeInto('#holding-url', '');
    dialog.querySelector<HTMLButtonElement>('button[type="submit"]')!.click();
    const put = http.expectOne('/api/holdings/h1');
    expect(put.request.method).toBe('PUT');
    expect(put.request.body).toEqual({ note: 'original, seen 2026', url: null });
    put.flush(null, noContent);
    await pendingRequest(http, url);
  });

  it('asks before removing a holding, and says in a toast why one is refused', async () => {
    const toasts = TestBed.inject(Toasts);
    const shown = vi.spyOn(toasts, 'error').mockImplementation(() => undefined);
    const el = await open(
      source({
        holdings: [
          { id: 'h1', repositoryId: 'r1', untrusted: { repositoryName: 'Parish office', note: null, url: null } },
          { id: 'h2', repositoryId: 'r2', untrusted: { repositoryName: 'FamilySearch', note: null, url: null } },
        ],
        files: [fileView('m1', 'a.pdf', 'application/pdf', 10, null, ['h1'])],
      }),
    );

    menuItem(holdingRow(el, 'FamilySearch'), 'Remove')!.click();
    await dialogDrawn(confirmDialog);
    expect(document.body.querySelector(confirmDialog)!.textContent).toContain('Remove FamilySearch from this source?');
    findButton(document.body.querySelector(confirmDialog)!, 'Cancel')!.click();
    TestBed.tick();
    await vi.waitFor(() => expect(document.body.querySelector(confirmDialog)).toBeNull());
    http.expectNone('/api/holdings/h2');

    menuItem(holdingRow(el, 'FamilySearch'), 'Remove')!.click();
    await dialogDrawn(confirmDialog);
    findButton(document.body.querySelector(confirmDialog)!, 'Remove')!.click();
    const refused = await pendingRequest(http, '/api/holdings/h2');
    expect(refused.request.method).toBe('DELETE');
    refused.flush({ code: 'holding_in_use', message: "Citations name this repository's copy. Remove it from those citations first." }, { status: 400, statusText: 'Bad Request' });
    expect(shown).toHaveBeenCalledWith('Could not remove FamilySearch', "Citations name this repository's copy. Remove it from those citations first.");
    expect(el.querySelector('[role="alert"]')).toBeNull();
    await vi.waitFor(() => expect(document.body.querySelector(confirmDialog)).toBeNull());

    menuItem(holdingRow(el, 'Parish office'), 'Remove')!.click();
    await dialogDrawn(confirmDialog);
    findButton(document.body.querySelector(confirmDialog)!, 'Remove')!.click();
    const removed = await pendingRequest(http, '/api/holdings/h1');
    expect(removed.request.method).toBe('DELETE');
    removed.flush(null, noContent);
    (await pendingRequest(http, url)).flush(source({ holdings: [{ id: 'h2', repositoryId: 'r2', untrusted: { repositoryName: 'FamilySearch', note: null, url: null } }] }));
    await vi.waitFor(() => {
      TestBed.tick();
      expect(el.querySelectorAll('.holdings li').length).toBe(1);
    });
    expect(shown).toHaveBeenCalledTimes(1);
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

  it('asks before closing Add repository once a repository is picked or added, not while its name is searched', async () => {
    const el = await open(source());
    const openAdd = async () => {
      findButton(el.querySelector('.holdings')!, 'Add')!.click();
      await dialogDrawn('app-holding-dialog');
    };
    const search = async (name: string, found: string[]) => {
      typeInto('app-holding-dialog input[role="combobox"]', name);
      TestBed.tick();
      await answerRepositorySearch(http, name, found);
      TestBed.tick();
    };
    const option = () => Array.from(document.body.querySelectorAll<HTMLElement>('[role="option"]'));

    await openAdd();
    await search('Family', ['FamilySearch']);
    cancelDialog('app-holding-dialog');
    await dialogGone('app-holding-dialog');

    await openAdd();
    await search('Family', ['FamilySearch']);
    option()[0].click();
    TestBed.tick();
    cancelDialog('app-holding-dialog');
    await answerDiscardQuestion('Discard');
    await dialogGone('app-holding-dialog');

    await openAdd();
    await search('Maribojoc parish', []);
    option().at(-1)!.click();
    TestBed.tick();
    cancelDialog('app-holding-dialog');
    await answerDiscardQuestion('Discard');
    await dialogGone('app-holding-dialog');
    http.expectNone('/api/sources/s1/holdings');
  });

  it('a holding typed but not chosen is not saved', async () => {
    const el = await open(source());
    findButton(el.querySelector('.holdings')!, 'Add')!.click();
    await dialogDrawn('app-holding-dialog');
    const dialog = document.body.querySelector('app-holding-dialog')!;
    const box = dialog.querySelector<HTMLInputElement>('input[role="combobox"]')!;
    box.value = 'Parish archive';
    box.dispatchEvent(new Event('input'));
    TestBed.tick();
    http.match((r) => r.url === '/api/search');
    dialog.querySelector<HTMLButtonElement>('button[type="submit"]')!.click();
    TestBed.tick();
    http.expectNone('/api/sources/s1/holdings');
    expect(dialog.textContent).toContain('Choose a repository or add a new one.');
  });

  /** A file uploaded as `originalFileName`, named `name` when it was renamed. */
  function fileView(id: string, originalFileName: string, contentType: string, byteSize: number, name: string | null = null, holdingIds: string[] = [], notes: string | null = null): MediaView {
    return { mediaId: id, citationId: null, citationHoldingId: null, sourceId: 's1', holdingIds, contentType, byteSize, sha256: id, untrusted: { name: name ?? originalFileName, originalFileName, notes } };
  }

  /** The same file under another name, as the page loads it once a rename is saved. */
  function renamed(file: MediaView, name: string): MediaView {
    return { ...file, untrusted: { ...file.untrusted, name } };
  }

  /** Chooses the files in the file input, as the file picker would. */
  function choose(input: HTMLInputElement, ...files: File[]): void {
    Object.defineProperty(input, 'files', { value: files, configurable: true });
    input.dispatchEvent(new Event('change'));
  }

  function withFiles(files: MediaView[]): SourcePageView {
    return { ...source(), files };
  }

  const familySearch = { id: 'h1', repositoryId: 'r1', untrusted: { repositoryName: 'FamilySearch', note: null, url: null } };
  const parishOffice = { id: 'h2', repositoryId: 'r2', untrusted: { repositoryName: 'Parish office', note: null, url: null } };

  function heldAtTwo(files: MediaView[]): SourcePageView {
    return { ...source(), holdings: [familySearch, parishOffice], files };
  }

  const picker = (el: HTMLElement) => el.querySelector<HTMLInputElement>('input[aria-label="Files for this source"]')!;
  const uploadPosts = () => http.match((r) => r.url === '/api/sources/s1/files');
  const sheet = () => document.body.querySelector<HTMLElement>('.file-sheet')!;
  const nameBox = () => sheet().querySelector<HTMLInputElement>('input.name-box')!;
  const notesBox = () => sheet().querySelector<HTMLTextAreaElement>('textarea.notes-box')!;

  function typeInBox(box: HTMLInputElement | HTMLTextAreaElement, text: string): void {
    box.value = text;
    box.dispatchEvent(new Event('input'));
    TestBed.tick();
  }

  const typeName = (text: string) => typeInBox(nameBox(), text);

  async function openSheet(el: HTMLElement, title: string): Promise<void> {
    Array.from(el.querySelectorAll<HTMLButtonElement>('.source-files .open-file'))
      .find((b) => b.querySelector('.file-title')!.textContent!.trim() === title)!
      .click();
    await dialogDrawn('.file-sheet');
  }

  function chooseFrom(el: HTMLElement, repositoryName: string): void {
    const select = el.querySelector<HTMLSelectElement>('.source-files select.from')!;
    select.value = Array.from(select.options).find((option) => option.textContent!.trim() === repositoryName)!.value;
    select.dispatchEvent(new Event('change'));
    TestBed.tick();
  }

  it("lists the source's files once, titled by name", async () => {
    const el = await open(withFiles([fileView('m1', 'Page2.pdf', 'application/pdf', 2048, 'Cover'), fileView('m2', 'page9.jpg', 'image/jpeg', 1_500_000)]));
    const rows = Array.from(el.querySelectorAll('.source-files .file'));
    expect(rows.map((row) => row.querySelector('.file-title')!.textContent!.trim())).toEqual(['Cover', 'page9.jpg']);
    expect(rows.map((row) => row.querySelector('.file-meta')!.textContent!.trim())).toEqual(['PDF, 2.0 KB', 'JPEG, 1.4 MB']);
    expect(rows[0].querySelector('img')).toBeNull();
    const thumbnail = rows[1].querySelector('img')!;
    expect(thumbnail.getAttribute('src')).toBe('/api/media/m2/thumbnail/small');
    expect(thumbnail.getAttribute('loading')).toBe('lazy');
    expect(el.querySelector('.source-files .drop-hint')).toBeNull();
  });

  it("shows an image file's small thumbnail and its type icon when the thumbnail fails", async () => {
    const el = await open(withFiles([fileView('m2', 'page9.jpg', 'image/jpeg', 1_500_000)]));
    const row = el.querySelector('.source-files .file')!;
    const thumbnail = row.querySelector('img')!;
    expect(thumbnail.getAttribute('src')).toBe('/api/media/m2/thumbnail/small');
    expect(thumbnail.getAttribute('loading')).toBe('lazy');

    thumbnail.dispatchEvent(new Event('error'));
    TestBed.tick();
    expect(row.querySelector('img')).toBeNull();
    expect(row.querySelector('.open-file ng-icon')).not.toBeNull();
  });

  it('lists the source\'s files once with the repositories each came from', async () => {
    const el = await open(heldAtTwo([fileView('m1', 'scan 9.png', 'image/png', 10, null, ['h1', 'h2']), fileView('m2', 'letter.pdf', 'application/pdf', 10)]));
    expect(el.querySelector('.source-files h2')!.textContent!.trim()).toBe('Files');
    const rows = Array.from(el.querySelectorAll('.source-files .file'));
    expect(rows.length).toBe(2);
    expect(rows[0].querySelector('.file-from')!.textContent!.trim()).toBe('From FamilySearch, Parish office');
    expect(rows[1].querySelector('.file-from')).toBeNull();
    expect(el.querySelectorAll('.holdings .file').length).toBe(0);
  });

  it('shows the Files section on a source with no holdings and no files, and says where to drop them', async () => {
    const el = await open(source({ holdings: [] }));
    expect(el.querySelector('.source-files h2')!.textContent!.trim()).toBe('Files');
    expect(el.querySelector('.source-files .drop-hint')!.textContent).toContain('No files yet. Drop files here to save them on this source.');
    expect(el.querySelector('.source-files select.from')).toBeNull();
  });

  it('skips a holding the source does not have when naming where a file came from', async () => {
    const el = await open(heldAtTwo([fileView('m1', 'a.pdf', 'application/pdf', 10, null, ['gone', 'h2'])]));
    expect(el.querySelector('.source-files .file-from')!.textContent!.trim()).toBe('From Parish office');
  });

  it('uploads the files chosen one after another, each with its progress', async () => {
    const el = await open(withFiles([]));
    const first = new File(['abc'], 'page10.jpg', { type: 'image/jpeg' });
    const second = new File(['def'], 'page11.jpg', { type: 'image/jpeg' });
    choose(picker(el), first, second);
    TestBed.tick();

    const [post] = uploadPosts();
    expect(post.request.method).toBe('POST');
    expect(post.request.urlWithParams).toBe('/api/sources/s1/files?fileName=page10.jpg');
    expect(post.request.body).toBe(first);
    post.event({ type: HttpEventType.UploadProgress, loaded: 40, total: 100 });
    TestBed.tick();
    const uploads = () => Array.from(el.querySelectorAll('.source-files .upload'));
    expect(uploads().map((row) => row.querySelector('.upload-status')!.textContent!.trim())).toEqual(['40%', 'Waiting']);

    post.flush({ id: 'm3', created: true });
    TestBed.tick();
    (await pendingRequest(http, url)).flush(withFiles([fileView('m3', 'page10.jpg', 'image/jpeg', 3)]));
    const [next] = uploadPosts();
    expect(next.request.body).toBe(second);
    next.flush({ id: 'm4', created: true });
    (await pendingRequest(http, url)).flush(withFiles([fileView('m3', 'page10.jpg', 'image/jpeg', 3), fileView('m4', 'page11.jpg', 'image/jpeg', 3)]));
    await vi.waitFor(() => {
      TestBed.tick();
      expect(uploads()).toEqual([]);
      expect(el.querySelectorAll('.source-files .file').length).toBe(2);
    });
  });

  it('shows the Came from bar during and after an upload and tags the whole batch', async () => {
    const el = await open(heldAtTwo([]));
    // No From dropdown is shown before files are added.
    expect(el.querySelector('.source-files .upload-batch')).toBeNull();
    expect(el.querySelector('.source-files select.from')).toBeNull();

    const a = new File(['abc'], 'a.pdf');
    const b = new File(['def'], 'b.pdf');
    choose(picker(el), a, b);
    TestBed.tick();

    const select = el.querySelector<HTMLSelectElement>('.source-files .upload-batch select.from')!;
    expect(Array.from(select.options).map((option) => option.textContent!.trim())).toEqual(['Unspecified', 'FamilySearch', 'Parish office']);
    expect(select.value).toBe('');
    expect(el.querySelector('.source-files .batch-summary')!.textContent!.trim()).toBe('Uploading 2 files');

    const [first] = uploadPosts();
    expect(first.request.params.has('holdingId')).toBe(false);
    expect(first.request.params.get('fileName')).toBe('a.pdf');

    // Picking a holding while the first file is in flight tags the waiting file directly and updates the first once it lands.
    chooseFrom(el, 'Parish office');
    first.flush({ id: 'm1', created: true });
    TestBed.tick();
    (await pendingRequest(http, url)).flush(heldAtTwo([fileView('m1', 'a.pdf', 'application/pdf', 3)]));

    const putFirst = http.expectOne('/api/media/m1');
    expect(putFirst.request.method).toBe('PUT');
    expect(putFirst.request.body).toEqual({ name: 'a.pdf', notes: '', holdingIds: ['h2'] });
    putFirst.flush(null, noContent);
    (await pendingRequest(http, url)).flush(heldAtTwo([fileView('m1', 'a.pdf', 'application/pdf', 3, null, ['h2'])]));

    const [second] = uploadPosts();
    expect(second.request.params.get('holdingId')).toBe('h2');
    expect(second.request.params.get('fileName')).toBe('b.pdf');
    second.flush({ id: 'm2', created: true });
    (await pendingRequest(http, url)).flush(heldAtTwo([fileView('m1', 'a.pdf', 'application/pdf', 3, null, ['h2']), fileView('m2', 'b.pdf', 'application/pdf', 3, null, ['h2'])]));

    await vi.waitFor(() => {
      TestBed.tick();
      expect(el.querySelector('.source-files .batch-summary')!.textContent!.trim()).toBe('Added 2 files');
      expect(el.querySelector('.source-files .batch-save-state')!.textContent!.trim()).toBe('Saved');
    });

    el.querySelector<HTMLButtonElement>('.source-files button.batch-done')!.click();
    TestBed.tick();
    expect(el.querySelector('.source-files .upload-batch')).toBeNull();
  });

  it('uploads files dropped on the Files section and tags them from the Came from bar afterwards', async () => {
    const el = await open(heldAtTwo([]));
    const file = new File(['abc'], 'scan.tif', { type: 'image/tiff' });
    // The test browser has no DataTransfer, so the drop carries a stand-in with the files.
    const drop = Object.assign(new Event('drop', { bubbles: true, cancelable: true }), { dataTransfer: { files: [file], types: ['Files'] } });
    el.querySelector('app-source-files')!.dispatchEvent(drop);
    TestBed.tick();
    const [post] = uploadPosts();
    expect(post.request.body).toBe(file);
    expect(post.request.params.has('holdingId')).toBe(false);
    post.flush({ id: 'm1', created: true });
    (await pendingRequest(http, url)).flush(heldAtTwo([fileView('m1', 'scan.tif', 'image/tiff', 3)]));
    TestBed.tick();

    expect(el.querySelector('.source-files .batch-summary')!.textContent!.trim()).toBe('Added 1 file');
    chooseFrom(el, 'FamilySearch');
    const put = http.expectOne('/api/media/m1');
    expect(put.request.method).toBe('PUT');
    expect(put.request.body).toEqual({ name: 'scan.tif', notes: '', holdingIds: ['h1'] });
    put.flush(null, noContent);
    (await pendingRequest(http, url)).flush(heldAtTwo([fileView('m1', 'scan.tif', 'image/tiff', 3, null, ['h1'])]));

    chooseFrom(el, 'Unspecified');
    const clear = http.expectOne('/api/media/m1');
    expect(clear.request.body).toEqual({ name: 'scan.tif', notes: '', holdingIds: [] });
    clear.flush(null, noContent);
    (await pendingRequest(http, url)).flush(heldAtTwo([fileView('m1', 'scan.tif', 'image/tiff', 3)]));
  });

  it('uploads files pasted on the Files section', async () => {
    const el = await open(withFiles([]));
    const file = new File(['abc'], 'shot.png', { type: 'image/png' });
    const paste = Object.assign(new Event('paste', { bubbles: true, cancelable: true }), { clipboardData: { files: [file] } });
    el.querySelector('app-source-files')!.dispatchEvent(paste);
    TestBed.tick();
    const [post] = uploadPosts();
    expect(post.request.body).toBe(file);
    post.flush({ id: 'm1', created: true });
    (await pendingRequest(http, url)).flush(withFiles([]));
  });

  it('says why an upload failed, and tries it again or sets it aside', async () => {
    const el = await open(withFiles([]));
    choose(picker(el), new File(['abc'], 'big.zip'));
    TestBed.tick();
    uploadPosts()[0].flush({ code: 'media_too_large', message: 'That file is too large.' }, { status: 400, statusText: 'Bad Request' });
    TestBed.tick();
    expect(el.querySelector('.source-files .upload [role="alert"]')!.textContent).toContain('That file is too large.');

    el.querySelector<HTMLButtonElement>('.source-files .upload button.retry')!.click();
    TestBed.tick();
    uploadPosts()[0].flush({ code: 'media_too_large', message: 'That file is too large.' }, { status: 400, statusText: 'Bad Request' });
    TestBed.tick();
    expect(el.querySelector('.source-files .upload button.dismiss')!.getAttribute('aria-label')).toBe('Dismiss big.zip');
    el.querySelector<HTMLButtonElement>('.source-files .upload button.dismiss')!.click();
    TestBed.tick();
    expect(el.querySelector('.source-files .upload')).toBeNull();
    http.expectNone(url);
  });

  it('cancels an upload being sent and goes on to the next', async () => {
    const el = await open(withFiles([]));
    choose(picker(el), new File(['abc'], 'a.pdf'), new File(['def'], 'b.pdf'));
    TestBed.tick();
    const [post] = uploadPosts();
    const cancel = el.querySelector<HTMLButtonElement>('.source-files .upload button.dismiss')!;
    expect(cancel.getAttribute('aria-label')).toBe('Cancel a.pdf');
    cancel.click();
    TestBed.tick();
    expect(post.cancelled).toBe(true);
    // The cancelled file may have reached the server already, so the page loads again to show it if it did.
    (await pendingRequest(http, url)).flush(withFiles([]));
    const [next] = uploadPosts();
    expect(next.request.urlWithParams).toBe('/api/sources/s1/files?fileName=b.pdf');
    next.flush({ id: 'm2', created: true });
    (await pendingRequest(http, url)).flush(withFiles([]));
  });

  it('says when a file is already saved on the source', async () => {
    const el = await open(withFiles([fileView('m1', 'Page2.pdf', 'application/pdf', 2048, 'Cover')]));
    choose(picker(el), new File(['abc'], 'Page2 copy.pdf'));
    TestBed.tick();
    uploadPosts()[0].flush({ id: 'm1', created: false });
    TestBed.tick();
    expect(el.querySelector('.source-files .upload .upload-message')!.textContent).toContain('Already saved on this source as Cover.');
    http.expectNone(url);
  });

  it('preserves existing holdings when tagging a duplicate file from the Came from bar', async () => {
    const el = await open(heldAtTwo([fileView('m1', 'Page2.pdf', 'application/pdf', 2048, 'Cover', ['h1'])]));
    choose(picker(el), new File(['abc'], 'Page2 copy.pdf'));
    TestBed.tick();
    const [post] = uploadPosts();
    post.flush({ id: 'm1', created: false });
    TestBed.tick();
    expect(el.querySelector('.source-files .upload .upload-message')!.textContent).toContain('Already saved on this source as Cover.');

    chooseFrom(el, 'Parish office');
    const put = http.expectOne('/api/media/m1');
    expect(put.request.method).toBe('PUT');
    expect(put.request.body).toEqual({ name: 'Cover', notes: '', holdingIds: ['h1', 'h2'] });
    put.flush(null, noContent);
    (await pendingRequest(http, url)).flush(heldAtTwo([fileView('m1', 'Page2.pdf', 'application/pdf', 2048, 'Cover', ['h1', 'h2'])]));
    await vi.waitFor(() => {
      TestBed.tick();
      expect(el.querySelector('.source-files .file-from')!.textContent!.trim()).toBe('From FamilySearch, Parish office');
    });
  });

  it('finishes queued Came from updates for an earlier batch when a new batch starts', async () => {
    const el = await open(heldAtTwo([]));
    choose(picker(el), new File(['a'], 'a.pdf'), new File(['b'], 'b.pdf'));
    TestBed.tick();
    uploadPosts()[0].flush({ id: 'm1', created: true });
    (await pendingRequest(http, url)).flush(heldAtTwo([fileView('m1', 'a.pdf', 'application/pdf', 1)]));
    uploadPosts()[0].flush({ id: 'm2', created: true });
    (await pendingRequest(http, url)).flush(heldAtTwo([fileView('m1', 'a.pdf', 'application/pdf', 1), fileView('m2', 'b.pdf', 'application/pdf', 1)]));
    TestBed.tick();

    chooseFrom(el, 'FamilySearch');
    const putFirst = http.expectOne('/api/media/m1');

    // Start a second batch while the first batch's tagging PUT is still in flight.
    choose(picker(el), new File(['c'], 'c.pdf'));
    TestBed.tick();
    expect(putFirst.cancelled).toBe(false);
    const [thirdPost] = uploadPosts();
    expect(thirdPost.request.params.has('holdingId')).toBe(false);

    putFirst.flush(null, noContent);
    (await pendingRequest(http, url)).flush(heldAtTwo([fileView('m1', 'a.pdf', 'application/pdf', 1, null, ['h1']), fileView('m2', 'b.pdf', 'application/pdf', 1)]));
    const putSecond = http.expectOne('/api/media/m2');
    expect(putSecond.request.body).toEqual({ name: 'b.pdf', notes: '', holdingIds: ['h1'] });
    putSecond.flush(null, noContent);
    (await pendingRequest(http, url)).flush(heldAtTwo([fileView('m1', 'a.pdf', 'application/pdf', 1, null, ['h1']), fileView('m2', 'b.pdf', 'application/pdf', 1, null, ['h1'])]));

    thirdPost.flush({ id: 'm3', created: true });
    (await pendingRequest(http, url)).flush(heldAtTwo([fileView('m1', 'a.pdf', 'application/pdf', 1, null, ['h1']), fileView('m2', 'b.pdf', 'application/pdf', 1, null, ['h1']), fileView('m3', 'c.pdf', 'application/pdf', 1)]));
  });

  it('prunes a removed file from the active batch so remaining files can still be tagged', async () => {
    const el = await open(heldAtTwo([]));
    choose(picker(el), new File(['a'], 'a.pdf'), new File(['b'], 'b.pdf'));
    TestBed.tick();
    uploadPosts()[0].flush({ id: 'm1', created: true });
    (await pendingRequest(http, url)).flush(heldAtTwo([fileView('m1', 'a.pdf', 'application/pdf', 1)]));
    uploadPosts()[0].flush({ id: 'm2', created: true });
    (await pendingRequest(http, url)).flush(heldAtTwo([fileView('m1', 'a.pdf', 'application/pdf', 1), fileView('m2', 'b.pdf', 'application/pdf', 1)]));
    TestBed.tick();

    // Remove a.pdf via the sheet; the reloaded source no longer lists m1.
    await openSheet(el, 'a.pdf');
    sheet().querySelector<HTMLButtonElement>('button.sheet-remove')!.click();
    await dialogDrawn(confirmDialog);
    findButton(document.body.querySelector(confirmDialog)!, 'Remove')!.click();
    (await pendingRequest(http, '/api/media/m1')).flush(null, noContent);
    (await pendingRequest(http, url)).flush(heldAtTwo([fileView('m2', 'b.pdf', 'application/pdf', 1)]));
    TestBed.tick();

    chooseFrom(el, 'Parish office');
    http.expectNone('/api/media/m1');
    const putSecond = http.expectOne('/api/media/m2');
    expect(putSecond.request.body).toEqual({ name: 'b.pdf', notes: '', holdingIds: ['h2'] });
    putSecond.flush(null, noContent);
    (await pendingRequest(http, url)).flush(heldAtTwo([fileView('m2', 'b.pdf', 'application/pdf', 1, null, ['h2'])]));
  });

  it('reloads instead of overwriting when a duplicate file was not yet loaded in the list', async () => {
    const el = await open(heldAtTwo([]));
    choose(picker(el), new File(['abc'], 'copy.pdf'));
    TestBed.tick();
    uploadPosts()[0].flush({ id: 'm9', created: false });
    TestBed.tick();
    expect(el.querySelector('.source-files .upload .upload-message')!.textContent).toContain('Already saved on this source.');
    // Reloads so the missing file's real metadata is fetched, and does not show the batch bar for an unknown duplicate.
    (await pendingRequest(http, url)).flush(heldAtTwo([fileView('m9', 'orig.pdf', 'application/pdf', 3, 'Cover', ['h1'], 'Folio 12')]));
    TestBed.tick();
    expect(el.querySelector('.source-files .upload-batch')).toBeNull();
  });

  it('reverts the Came from choice when saving fails so the user can retry it, without tagging remaining files in the batch', async () => {
    const shown = vi.spyOn(TestBed.inject(Toasts), 'error').mockImplementation(() => undefined);
    const el = await open(heldAtTwo([]));
    choose(picker(el), new File(['a'], 'a.pdf'), new File(['b'], 'b.pdf'));
    TestBed.tick();
    uploadPosts()[0].flush({ id: 'm1', created: true });
    (await pendingRequest(http, url)).flush(heldAtTwo([fileView('m1', 'a.pdf', 'application/pdf', 1)]));
    uploadPosts()[0].flush({ id: 'm2', created: true });
    (await pendingRequest(http, url)).flush(heldAtTwo([fileView('m1', 'a.pdf', 'application/pdf', 1), fileView('m2', 'b.pdf', 'application/pdf', 1)]));
    TestBed.tick();

    chooseFrom(el, 'FamilySearch');
    http.expectOne('/api/media/m1').flush({ message: 'Try again.' }, { status: 500, statusText: 'Server Error' });
    TestBed.tick();
    http.expectNone('/api/media/m2');
    expect(shown).toHaveBeenCalledExactlyOnceWith('Could not set where these files came from', 'Try again.');
    expect(el.querySelector<HTMLSelectElement>('.source-files .upload-batch select.from')!.value).toBe('');
    expect(el.querySelector('.source-files .batch-save-state')).toBeNull();

    // Re-selecting FamilySearch retries the save for both files.
    chooseFrom(el, 'FamilySearch');
    const retryFirst = http.expectOne('/api/media/m1');
    expect(retryFirst.request.body).toEqual({ name: 'a.pdf', notes: '', holdingIds: ['h1'] });
    retryFirst.flush(null, noContent);
    (await pendingRequest(http, url)).flush(heldAtTwo([fileView('m1', 'a.pdf', 'application/pdf', 1, null, ['h1']), fileView('m2', 'b.pdf', 'application/pdf', 1)]));
    const retrySecond = http.expectOne('/api/media/m2');
    expect(retrySecond.request.body).toEqual({ name: 'b.pdf', notes: '', holdingIds: ['h1'] });
    retrySecond.flush(null, noContent);
    (await pendingRequest(http, url)).flush(heldAtTwo([fileView('m1', 'a.pdf', 'application/pdf', 1, null, ['h1']), fileView('m2', 'b.pdf', 'application/pdf', 1, null, ['h1'])]));
  });

  it('sends the reverted holding when Came from is switched back while a tag save is in flight', async () => {
    const el = await open(heldAtTwo([]));
    choose(picker(el), new File(['a'], 'a.pdf'));
    TestBed.tick();
    uploadPosts()[0].flush({ id: 'm1', created: true });
    (await pendingRequest(http, url)).flush(heldAtTwo([fileView('m1', 'a.pdf', 'application/pdf', 1)]));
    TestBed.tick();

    chooseFrom(el, 'FamilySearch');
    const putAdd = http.expectOne('/api/media/m1');
    expect(putAdd.request.body).toEqual({ name: 'a.pdf', notes: '', holdingIds: ['h1'] });

    // Switch back to Unspecified before putAdd resolves.
    chooseFrom(el, 'Unspecified');
    putAdd.flush(null, noContent);
    (await pendingRequest(http, url)).flush(heldAtTwo([fileView('m1', 'a.pdf', 'application/pdf', 1, null, ['h1'])]));
    TestBed.tick();

    // The revert PUT must be sent so server and UI stay in sync.
    const putClear = http.expectOne('/api/media/m1');
    expect(putClear.request.body).toEqual({ name: 'a.pdf', notes: '', holdingIds: [] });
    putClear.flush(null, noContent);
    (await pendingRequest(http, url)).flush(heldAtTwo([fileView('m1', 'a.pdf', 'application/pdf', 1)]));
    await vi.waitFor(() => {
      TestBed.tick();
      expect(el.querySelector('.source-files .batch-save-state')!.textContent!.trim()).toBe('Saved');
    });
  });

  it('rolls back to the last confirmed holding when consecutive Came from saves fail', async () => {
    const el = await open(heldAtTwo([]));
    choose(picker(el), new File(['a'], 'a.pdf'));
    TestBed.tick();
    uploadPosts()[0].flush({ id: 'm1', created: true });
    (await pendingRequest(http, url)).flush(heldAtTwo([fileView('m1', 'a.pdf', 'application/pdf', 1)]));
    TestBed.tick();

    chooseFrom(el, 'FamilySearch');
    const firstPut = http.expectOne('/api/media/m1');
    // Switch to Parish office while the first save is still in flight.
    chooseFrom(el, 'Parish office');
    firstPut.flush({ message: 'Try again.' }, { status: 500, statusText: 'Server Error' });
    TestBed.tick();
    const secondPut = http.expectOne('/api/media/m1');
    secondPut.flush({ message: 'Try again.' }, { status: 500, statusText: 'Server Error' });
    TestBed.tick();

    // Must roll back to Unspecified (the last confirmed holding), not unsaved FamilySearch.
    expect(el.querySelector<HTMLSelectElement>('.source-files .upload-batch select.from')!.value).toBe('');
  });

  it('rolls back to Unspecified when a holding chosen during the first upload fails to save after upload', async () => {
    const el = await open(heldAtTwo([]));
    choose(picker(el), new File(['a'], 'a.pdf'));
    TestBed.tick();

    // Pick FamilySearch while the first upload is still in flight with no holding.
    chooseFrom(el, 'FamilySearch');
    uploadPosts()[0].flush({ id: 'm1', created: true });
    TestBed.tick();
    (await pendingRequest(http, url)).flush(heldAtTwo([fileView('m1', 'a.pdf', 'application/pdf', 1)]));

    http.expectOne('/api/media/m1').flush({ message: 'Try again.' }, { status: 500, statusText: 'Server Error' });
    TestBed.tick();
    expect(el.querySelector<HTMLSelectElement>('.source-files .upload-batch select.from')!.value).toBe('');
  });

  it('does not confirm the batch holding while another file is still uploading with a different holding', async () => {
    const el = await open(heldAtTwo([]));
    choose(picker(el), new File(['a'], 'a.pdf'), new File(['b'], 'b.pdf'));
    TestBed.tick();

    // First file lands untagged; second file starts uploading untagged.
    uploadPosts()[0].flush({ id: 'm1', created: true });
    TestBed.tick();
    (await pendingRequest(http, url)).flush(heldAtTwo([fileView('m1', 'a.pdf', 'application/pdf', 1)]));
    const [secondPost] = uploadPosts();

    // Pick FamilySearch while b.pdf is still uploading untagged; m1's tag PUT succeeds first.
    chooseFrom(el, 'FamilySearch');
    http.expectOne('/api/media/m1').flush(null, noContent);
    (await pendingRequest(http, url)).flush(heldAtTwo([fileView('m1', 'a.pdf', 'application/pdf', 1, null, ['h1'])]));
    TestBed.tick();
    expect(el.querySelector('.source-files .batch-save-state')).toBeNull();

    // When b.pdf finishes and its follow-up tag PUT fails, the dropdown must roll back to Unspecified so it can be retried.
    secondPost.flush({ id: 'm2', created: true });
    TestBed.tick();
    (await pendingRequest(http, url)).flush(heldAtTwo([fileView('m1', 'a.pdf', 'application/pdf', 1, null, ['h1']), fileView('m2', 'b.pdf', 'application/pdf', 1)]));
    http.expectOne('/api/media/m2').flush({ message: 'Try again.' }, { status: 500, statusText: 'Server Error' });
    TestBed.tick();
    expect(el.querySelector<HTMLSelectElement>('.source-files .upload-batch select.from')!.value).toBe('');
  });

  it('confirms the batch holding once mismatched uploads clear so a later failed switch rolls back to it', async () => {
    const el = await open(heldAtTwo([]));
    choose(picker(el), new File(['a'], 'a.pdf'), new File(['b'], 'b.pdf'));
    TestBed.tick();

    // Pick FamilySearch while a.pdf is in flight untagged; b.pdf gets holdingId=h1.
    chooseFrom(el, 'FamilySearch');
    // a.pdf fails to upload; b.pdf uploads directly with h1.
    uploadPosts()[0].flush({ message: 'Too large.' }, { status: 400, statusText: 'Bad Request' });
    TestBed.tick();
    const [secondPost] = uploadPosts();
    expect(secondPost.request.params.get('holdingId')).toBe('h1');
    secondPost.flush({ id: 'm2', created: true });
    TestBed.tick();
    (await pendingRequest(http, url)).flush(heldAtTwo([fileView('m2', 'b.pdf', 'application/pdf', 1, null, ['h1'])]));

    // Switching to Parish office and failing must roll back to FamilySearch (h1), not Unspecified.
    chooseFrom(el, 'Parish office');
    http.expectOne('/api/media/m2').flush({ message: 'Try again.' }, { status: 500, statusText: 'Server Error' });
    TestBed.tick();
    expect(el.querySelector<HTMLSelectElement>('.source-files .upload-batch select.from')!.value).toBe('h1');
  });

  it('still tags an in-flight upload from a dismissed batch after a new batch starts', async () => {
    const el = await open(heldAtTwo([]));
    choose(picker(el), new File(['a'], 'a.pdf'));
    TestBed.tick();
    const [firstPost] = uploadPosts();

    // Choose FamilySearch while a.pdf is in flight untagged, dismiss the bar, then start a new batch.
    chooseFrom(el, 'FamilySearch');
    el.querySelector<HTMLButtonElement>('.source-files button.batch-done')!.click();
    TestBed.tick();
    choose(picker(el), new File(['c'], 'c.pdf'));
    TestBed.tick();

    // When a.pdf finishes, it must still receive its PUT for FamilySearch even though batch 2 is now active.
    firstPost.flush({ id: 'm1', created: true });
    TestBed.tick();
    (await pendingRequest(http, url)).flush(heldAtTwo([fileView('m1', 'a.pdf', 'application/pdf', 1)]));

    const putFirst = http.expectOne('/api/media/m1');
    expect(putFirst.request.body).toEqual({ name: 'a.pdf', notes: '', holdingIds: ['h1'] });
    putFirst.flush(null, noContent);
    (await pendingRequest(http, url)).flush(heldAtTwo([fileView('m1', 'a.pdf', 'application/pdf', 1, null, ['h1'])]));

    const [secondPost] = uploadPosts();
    expect(secondPost.request.params.has('holdingId')).toBe(false);
    secondPost.flush({ id: 'm2', created: true });
    (await pendingRequest(http, url)).flush(heldAtTwo([fileView('m1', 'a.pdf', 'application/pdf', 1, null, ['h1']), fileView('m2', 'c.pdf', 'application/pdf', 1)]));
  });

  it('preserves holdings added in the file sheet when Came from is later changed in the batch bar', async () => {
    const el = await open(heldAtTwo([]));
    choose(picker(el), new File(['a'], 'a.pdf'));
    TestBed.tick();
    uploadPosts()[0].flush({ id: 'm1', created: true });
    (await pendingRequest(http, url)).flush(heldAtTwo([fileView('m1', 'a.pdf', 'application/pdf', 1)]));
    TestBed.tick();

    // Open the file sheet and check FamilySearch.
    await openSheet(el, 'a.pdf');
    const checkbox = sheet().querySelectorAll<HTMLButtonElement>('.file-holdings [role="checkbox"]')[0];
    checkbox.click();
    TestBed.tick();
    const sheetPut = http.expectOne('/api/media/m1');
    expect(sheetPut.request.body).toEqual({ name: 'a.pdf', notes: '', holdingIds: ['h1'] });
    sheetPut.flush(null, noContent);
    (await pendingRequest(http, url)).flush(heldAtTwo([fileView('m1', 'a.pdf', 'application/pdf', 1, null, ['h1'])]));
    TestBed.tick();

    // Now pick Parish office in the batch bar; FamilySearch from the sheet must be kept.
    chooseFrom(el, 'Parish office');
    const batchPut = http.expectOne('/api/media/m1');
    expect(batchPut.request.body).toEqual({ name: 'a.pdf', notes: '', holdingIds: ['h1', 'h2'] });
    batchPut.flush(null, noContent);
    (await pendingRequest(http, url)).flush(heldAtTwo([fileView('m1', 'a.pdf', 'application/pdf', 1, null, ['h1', 'h2'])]));
  });

  it('re-tags a file when a later duplicate in the same batch re-adds a holding after switching back to Unspecified', async () => {
    const el = await open(heldAtTwo([]));
    choose(picker(el), new File(['a'], 'a.pdf'), new File(['a'], 'a-copy.pdf'));
    TestBed.tick();

    // Pick FamilySearch while a.pdf is in flight so a-copy.pdf starts with holdingId=h1.
    chooseFrom(el, 'FamilySearch');
    uploadPosts()[0].flush({ id: 'm1', created: true });
    TestBed.tick();
    (await pendingRequest(http, url)).flush(heldAtTwo([fileView('m1', 'a.pdf', 'application/pdf', 1)]));

    const putAdd = http.expectOne('/api/media/m1');
    expect(putAdd.request.body).toEqual({ name: 'a.pdf', notes: '', holdingIds: ['h1'] });
    putAdd.flush(null, noContent);
    (await pendingRequest(http, url)).flush(heldAtTwo([fileView('m1', 'a.pdf', 'application/pdf', 1, null, ['h1'])]));

    const [secondPost] = uploadPosts();
    expect(secondPost.request.params.get('holdingId')).toBe('h1');

    // Switch back to Unspecified while a-copy.pdf (carrying h1) is still in flight.
    chooseFrom(el, 'Unspecified');
    const putClear = http.expectOne('/api/media/m1');
    expect(putClear.request.body).toEqual({ name: 'a.pdf', notes: '', holdingIds: [] });
    putClear.flush(null, noContent);
    (await pendingRequest(http, url)).flush(heldAtTwo([fileView('m1', 'a.pdf', 'application/pdf', 1)]));

    // When a-copy.pdf finishes as a duplicate with sentHolding=h1, it must clear h1 again.
    secondPost.flush({ id: 'm1', created: false });
    TestBed.tick();
    (await pendingRequest(http, url)).flush(heldAtTwo([fileView('m1', 'a.pdf', 'application/pdf', 1, null, ['h1'])]));
    const putClearAgain = http.expectOne('/api/media/m1');
    expect(putClearAgain.request.body).toEqual({ name: 'a.pdf', notes: '', holdingIds: [] });
    putClearAgain.flush(null, noContent);
    (await pendingRequest(http, url)).flush(heldAtTwo([fileView('m1', 'a.pdf', 'application/pdf', 1)]));
  });

  it('opens a file in the sheet and saves its name with Enter', async () => {
    const el = await open(withFiles([fileView('m1', 'Page2.pdf', 'application/pdf', 2048, 'Cover')]));
    await openSheet(el, 'Cover');
    expect(sheet().querySelector('[hlmSheetTitle]')!.textContent!.trim()).toBe('Cover');
    expect(sheet().querySelector('.sheet-position')).toBeNull();
    expect(sheet().querySelector('button[aria-label="Next file"]')).toBeNull();
    expect(sheet().querySelector('.details')!.textContent).toContain('PDF');
    expect(sheet().querySelector('.no-preview')!.textContent).toContain('No preview for PDF files.');
    expect(sheet().querySelector('.uploaded-as')!.textContent!.trim()).toBe('Uploaded as Page2.pdf');
    expect(sheet().querySelector('a.sheet-download')!.getAttribute('href')).toBe('/api/media/m1');
    expect(sheet().querySelector('a.sheet-download')!.getAttribute('download')).toBe('Cover');
    expect(nameBox().value).toBe('Cover');
    expect(notesBox().value).toBe('');

    nameBox().dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter' }));
    http.expectNone('/api/media/m1');

    typeName('  Cover and index  ');
    nameBox().dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter' }));
    const put = http.expectOne('/api/media/m1');
    expect(put.request.method).toBe('PUT');
    expect(put.request.body).toEqual({ name: 'Cover and index', notes: '', holdingIds: [] });
    put.flush(null, noContent);
    TestBed.tick();
    expect(sheet().querySelector('.save-state')!.textContent!.trim()).toBe('Saved');
    (await pendingRequest(http, url)).flush(withFiles([fileView('m1', 'Page2.pdf', 'application/pdf', 2048, 'Cover and index')]));
    await vi.waitFor(() => {
      TestBed.tick();
      expect(el.querySelector('.source-files .file-title')!.textContent!.trim()).toBe('Cover and index');
    });
  });

  it('saves a changed name when the box loses focus, and a blank one takes back the name the file was uploaded under', async () => {
    const el = await open(withFiles([fileView('m1', 'Page2.pdf', 'application/pdf', 2048, 'Cover')]));
    await openSheet(el, 'Cover');
    typeName('   ');
    nameBox().dispatchEvent(new Event('blur'));
    const put = http.expectOne('/api/media/m1');
    expect(put.request.body).toEqual({ name: 'Page2.pdf', notes: '', holdingIds: [] });
    TestBed.tick();
    expect(nameBox().value).toBe('Page2.pdf');
    put.flush({ code: 'record_not_found', message: 'The media does not exist.' }, { status: 404, statusText: 'Not Found' });
    TestBed.tick();
    expect(sheet().querySelector('[role="alert"]')!.textContent).toContain('The media does not exist.');
  });

  it("saves a file's notes when the box loses focus, keeps Enter as a new line, and clears blank notes", async () => {
    const file = fileView('m1', 'Page2.pdf', 'application/pdf', 2048, null, [], 'Old note');
    const el = await open(withFiles([file]));
    await openSheet(el, 'Page2.pdf');
    expect(sheet().querySelector('.uploaded-as')).toBeNull();
    expect(notesBox().value).toBe('Old note');
    typeInBox(notesBox(), 'Page edge cut off.\nFrom the microfilm.');
    notesBox().dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter' }));
    http.expectNone('/api/media/m1');
    notesBox().dispatchEvent(new Event('blur'));
    const put = http.expectOne('/api/media/m1');
    expect(put.request.body).toEqual({ name: 'Page2.pdf', notes: 'Page edge cut off.\nFrom the microfilm.', holdingIds: [] });
    TestBed.tick();
    expect(sheet().querySelector('.save-state')!.textContent!.trim()).toBe('Saving…');
    put.flush(null, noContent);
    TestBed.tick();
    expect(sheet().querySelector('.save-state')!.textContent!.trim()).toBe('Saved');
    typeInBox(notesBox(), 'Page edge cut off.\nFrom the microfilm');
    expect(sheet().querySelector('.save-state')!.textContent!.trim()).toBe('');
    typeInBox(notesBox(), 'Page edge cut off.\nFrom the microfilm.');
    (await pendingRequest(http, url)).flush(withFiles([{ ...file, untrusted: { ...file.untrusted, notes: 'Page edge cut off.\nFrom the microfilm.' } }]));
    TestBed.tick();

    typeInBox(notesBox(), '  ');
    notesBox().dispatchEvent(new Event('blur'));
    const clear = http.expectOne('/api/media/m1');
    expect(clear.request.body).toEqual({ name: 'Page2.pdf', notes: '', holdingIds: [] });
    clear.flush(null, noContent);
    (await pendingRequest(http, url)).flush(withFiles([file]));
  });

  it('sends text typed while a name is saving once that save is done', async () => {
    const files = [fileView('m1', 'a.pdf', 'application/pdf', 10), fileView('m2', 'b.pdf', 'application/pdf', 10)];
    const el = await open(withFiles(files));
    await openSheet(el, 'a.pdf');
    typeName('Cover');
    nameBox().dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter' }));
    const first = http.expectOne('/api/media/m1');
    TestBed.tick();
    expect(sheet().querySelector('.save-state')!.textContent!.trim()).toBe('Saving…');
    typeName('Cover and index');
    nameBox().dispatchEvent(new Event('blur'));
    TestBed.tick();
    http.expectNone('/api/media/m1');

    first.flush(null, noContent);
    const second = http.expectOne('/api/media/m1');
    expect(second.request.body).toEqual({ name: 'Cover and index', notes: '', holdingIds: [] });
    second.flush(null, noContent);
    // The second save's reload replaces the first's, which is cancelled.
    for (const reload of http.match(url).filter((request) => !request.cancelled)) {
      reload.flush(withFiles([renamed(files[0], 'Cover and index'), files[1]]));
    }
  });

  it('offers the name being saved on a file opened again before the page loads, and sends no change for it', async () => {
    const files = [fileView('m1', 'a.pdf', 'application/pdf', 10), fileView('m2', 'b.pdf', 'application/pdf', 10)];
    const el = await open(withFiles(files));
    await openSheet(el, 'a.pdf');
    typeName('Cover');
    nameBox().dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter' }));
    const put = http.expectOne('/api/media/m1');
    await openSheet(el, 'b.pdf');
    TestBed.tick();
    await openSheet(el, 'a.pdf');
    TestBed.tick();
    expect(nameBox().value).toBe('Cover');

    put.flush(null, noContent);
    TestBed.tick();
    nameBox().dispatchEvent(new Event('blur'));
    http.expectNone('/api/media/m1');
    (await pendingRequest(http, url)).flush(withFiles([renamed(files[0], 'Cover'), files[1]]));
  });

  it("keeps each file's name typed during a save, and sends them in turn", async () => {
    const files = [fileView('m1', 'a.pdf', 'application/pdf', 10), fileView('m2', 'b.pdf', 'application/pdf', 10)];
    const el = await open(withFiles(files));
    await openSheet(el, 'a.pdf');
    typeName('A');
    nameBox().dispatchEvent(new Event('blur'));
    TestBed.tick();
    const first = http.expectOne('/api/media/m1');
    await openSheet(el, 'b.pdf');
    TestBed.tick();
    typeName('B');
    nameBox().dispatchEvent(new Event('blur'));
    http.expectNone('/api/media/m2');

    first.flush(null, noContent);
    const second = http.expectOne('/api/media/m2');
    expect(second.request.body).toEqual({ name: 'B', notes: '', holdingIds: [] });
    second.flush(null, noContent);
    for (const reload of http.match(url).filter((request) => !request.cancelled)) {
      reload.flush(withFiles(files));
    }
  });

  it('offers what the page loaded for a file saved while another was open, once the page has loaded it again', async () => {
    const files = [fileView('m1', 'a.pdf', 'application/pdf', 10), fileView('m2', 'b.pdf', 'application/pdf', 10)];
    const el = await open(withFiles(files));
    await openSheet(el, 'a.pdf');
    typeName('Cover');
    nameBox().dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter' }));
    const put = http.expectOne('/api/media/m1');
    await openSheet(el, 'b.pdf');
    TestBed.tick();
    put.flush(null, noContent);
    (await pendingRequest(http, url)).flush(withFiles([renamed(files[0], 'Cover'), files[1]]));
    TestBed.tick();

    // Renamed again elsewhere before the sheet opens it: the page's newer name wins over the one saved here.
    typeName('B');
    nameBox().dispatchEvent(new Event('blur'));
    http.expectOne('/api/media/m2').flush(null, noContent);
    (await pendingRequest(http, url)).flush(withFiles([renamed(files[0], 'Later'), renamed(files[1], 'B')]));
    await vi.waitFor(() => {
      TestBed.tick();
      expect(Array.from(el.querySelectorAll('.source-files .file-title')).map((title) => title.textContent!.trim())).toEqual(['Later', 'B']);
    });
    await openSheet(el, 'Later');
    TestBed.tick();
    expect(nameBox().value).toBe('Later');
    nameBox().dispatchEvent(new Event('blur'));
    http.expectNone('/api/media/m1');
  });

  it("changes a file's holdings from the sheet", async () => {
    const files = [fileView('m1', 'scan 9.png', 'image/png', 10, 'Cover', ['h1', 'h2']), fileView('m2', 'b.pdf', 'application/pdf', 10)];
    const el = await open(heldAtTwo(files));
    await openSheet(el, 'Cover');
    const boxes = () => Array.from(sheet().querySelectorAll<HTMLButtonElement>('.file-holdings [role="checkbox"]'));
    expect(Array.from(sheet().querySelectorAll('.file-holdings label')).map((label) => label.textContent!.trim())).toEqual(['FamilySearch', 'Parish office']);
    expect(boxes().map((box) => box.getAttribute('aria-checked'))).toEqual(['true', 'true']);

    boxes()[0].click();
    TestBed.tick();
    const put = http.expectOne('/api/media/m1');
    expect(put.request.method).toBe('PUT');
    expect(put.request.body).toEqual({ name: 'Cover', notes: '', holdingIds: ['h2'] });
    expect(sheet().querySelector('.save-state')!.textContent!.trim()).toBe('Saving…');
    put.flush(null, noContent);
    TestBed.tick();
    expect(sheet().querySelector('.save-state')!.textContent!.trim()).toBe('Saved');
    (await pendingRequest(http, url)).flush(heldAtTwo([{ ...files[0], holdingIds: ['h2'] }, files[1]]));
    await vi.waitFor(() => {
      TestBed.tick();
      expect(el.querySelector('.source-files .file-from')!.textContent!.trim()).toBe('From Parish office');
    });
    expect(boxes().map((box) => box.getAttribute('aria-checked'))).toEqual(['false', 'true']);

    boxes()[0].click();
    TestBed.tick();
    const again = http.expectOne('/api/media/m1');
    expect(again.request.body).toEqual({ name: 'Cover', notes: '', holdingIds: ['h1', 'h2'] });
    again.flush(null, noContent);
    (await pendingRequest(http, url)).flush(heldAtTwo(files));
  });

  it('offers no holdings in the sheet of a source that has none', async () => {
    const el = await open(source({ holdings: [], files: [fileView('m1', 'a.pdf', 'application/pdf', 10)] }));
    await openSheet(el, 'a.pdf');
    expect(sheet().querySelector('.file-holdings')).toBeNull();
  });

  it('shows a small file of no known type as text', async () => {
    const el = await open(withFiles([fileView('m1', 'notes.txt', 'application/octet-stream', 20)]));
    await openSheet(el, 'notes.txt');
    const get = http.expectOne('/api/media/m1');
    expect(get.request.responseType).toBe('arraybuffer');
    get.flush(Uint8Array.from(new TextEncoder().encode('<b>Molina</b>, f. 41')).buffer);
    TestBed.tick();
    const text = sheet().querySelector('.preview-text')!;
    expect(text.textContent).toBe('<b>Molina</b>, f. 41');
    expect(text.querySelector('b')).toBeNull();
  });

  it('shows no text for bytes that are not UTF-8', async () => {
    const el = await open(withFiles([fileView('m1', 'data.bin', 'application/octet-stream', 4)]));
    await openSheet(el, 'data.bin');
    http.expectOne('/api/media/m1').flush(new Uint8Array([0xff, 0xfe, 0x00, 0x01]).buffer);
    TestBed.tick();
    expect(sheet().querySelector('.preview-text')).toBeNull();
    expect(sheet().querySelector('.no-preview')!.textContent).toContain('No preview for this file.');
  });

  it('removes a file from its menu after asking', async () => {
    const el = await open(withFiles([fileView('m1', 'Page2.pdf', 'application/pdf', 2048)]));
    const row = el.querySelector('.source-files .file')!;
    const items = openRowMenu(row);
    expect(items.map((item) => item.textContent!.trim())).toEqual(['Open', 'Download', 'Rename', 'Remove']);
    items[3].click();
    await dialogDrawn(confirmDialog);
    const dialog = document.body.querySelector(confirmDialog)!;
    expect(dialog.textContent).toContain('Remove Page2.pdf from this source?');

    findButton(dialog, 'Cancel')!.click();
    TestBed.tick();
    await vi.waitFor(() => expect(document.body.querySelector(confirmDialog)).toBeNull());
    http.expectNone('/api/media/m1');

    menuItem(row, 'Remove')!.click();
    await dialogDrawn(confirmDialog);
    findButton(document.body.querySelector(confirmDialog)!, 'Remove')!.click();
    const del = await pendingRequest(http, '/api/media/m1');
    expect(del.request.method).toBe('DELETE');
    del.flush(null, noContent);
    (await pendingRequest(http, url)).flush(withFiles([]));
  });

  it('says in a toast why removing a file from its menu was refused', async () => {
    const shown = vi.spyOn(TestBed.inject(Toasts), 'error').mockImplementation(() => undefined);
    const el = await open(withFiles([fileView('m1', 'Page2.pdf', 'application/pdf', 2048)]));
    menuItem(el.querySelector('.source-files .file')!, 'Remove')!.click();
    await dialogDrawn(confirmDialog);
    findButton(document.body.querySelector(confirmDialog)!, 'Remove')!.click();
    (await pendingRequest(http, '/api/media/m1')).flush({ code: 'media_in_use', message: 'A person uses it as a photo.' }, { status: 400, statusText: 'Bad Request' });
    expect(shown).toHaveBeenCalledExactlyOnceWith('Could not remove Page2.pdf', 'A person uses it as a photo.');
    expect(el.querySelector('.source-files [role="alert"]')).toBeNull();
  });

  it('opens the sheet at the name box from Rename in its menu', async () => {
    const el = await open(withFiles([fileView('m1', 'Page2.pdf', 'application/pdf', 2048)]));
    menuItem(el.querySelector('.source-files .file')!, 'Rename')!.click();
    await dialogDrawn('.file-sheet');
    await vi.waitFor(() => expect(document.activeElement).toBe(nameBox()));
  });

  it('removes a file from the sheet, which then closes', async () => {
    const el = await open(withFiles([fileView('m1', 'Page2.pdf', 'application/pdf', 2048)]));
    await openSheet(el, 'Page2.pdf');
    sheet().querySelector<HTMLButtonElement>('button.sheet-remove')!.click();
    await dialogDrawn(confirmDialog);
    findButton(document.body.querySelector(confirmDialog)!, 'Remove')!.click();
    (await pendingRequest(http, '/api/media/m1')).flush(null, noContent);
    (await pendingRequest(http, url)).flush(withFiles([]));
    await vi.waitFor(() => {
      TestBed.tick();
      expect(document.body.querySelector('.file-sheet')).toBeNull();
    });
  });
});
