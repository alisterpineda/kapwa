import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, TestRequest, provideHttpClientTesting } from '@angular/common/http/testing';
import { Router, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { routes } from '../app.routes';
import { RepositoryPageView, IssueView } from '../core/models';
import { PageNames } from '../core/page-names';
import { confirmDialog, dialogDrawn, findButton, hostConfirmations, menuItem, noContent, openRowMenu, typeInto } from '../testing/dialog';
import { loadOnTryAgain } from '../testing/failed-load';
import { pendingRequest } from '../testing/http';
import { answerRecordIssues, expectRecordIssues, issueView, namingPeople } from '../testing/issue';
import { answerLinkedMemos } from '../testing/memo';
import { expectKeptRecordPage } from '../testing/kept-records';
import { missingRecordNotice } from '../testing/missing-record';

const url = '/api/repositories/r1';

function repository(overrides: Partial<RepositoryPageView> = {}): RepositoryPageView {
  return {
    id: 'r1',
    version: 1,
    untrusted: { name: 'Archivo de Bohol', notes: 'Closed on Sundays', url: null },
    sources: [
      { sourceId: 's9', holdingId: 'h1', untrusted: { title: 'Maribojoc baptisms', note: 'Shelf 4', url: null } },
      { sourceId: 's2', holdingId: 'h2', untrusted: { title: 'Loay burials', note: null, url: null } },
    ],
    ...overrides,
  };
}

describe('RepositoryPage', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter(routes)],
    });
    hostConfirmations();
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    document.body.querySelectorAll('.cdk-overlay-container').forEach((c) => (c.innerHTML = ''));
  });

  /** The page's read of the issues that show on the record, from the last `open`. */
  let issuesRead: TestRequest;

  async function open(body: RepositoryPageView | null, issues: IssueView[] = []): Promise<HTMLElement> {
    const created = RouterTestingHarness.create('/repositories/r1');
    await vi.waitFor(() => http.expectOne('/api/auth/me').flush({ userId: 'u1', userName: 'owner', role: 'editor' }));
    const harness = await created;
    const request = await pendingRequest(http, url);
    if (body) {
      request.flush(body);
    } else {
      request.flush({ code: 'repository_not_found', message: 'no' }, { status: 404, statusText: 'Not Found' });
    }
    await harness.fixture.whenStable();
    harness.detectChanges();
    if (body) {
      await answerLinkedMemos(http);
      await harness.fixture.whenStable();
      harness.detectChanges();
    }
    if (body) {
      issuesRead = await answerRecordIssues(http, issues);
      await harness.fixture.whenStable();
      harness.detectChanges();
    }
    return harness.routeNativeElement as HTMLElement;
  }

  it('shows the issues of the record', async () => {
    const issue = issueView('a', { ...namingPeople(['Ana Cruz'], { type: 'repository', id: 'r1' }), kind: 'living_name_in_text', detail: 'notes' });
    const el = await open(repository(), [issue]);

    expectRecordIssues(issuesRead, { type: 'repository', id: 'r1' }, el.querySelector('header + app-issue-notice'), 'Notes name a living person: Ana Cruz');
  });

  it('says it was opened, and offers a pin before its other buttons', async () => {
    const el = await open(repository());
    expectKeptRecordPage(http, el, { type: 'repository', id: 'r1' }, 'Archivo de Bohol');
  });

  it('shows a repository with its notes and its sources in the order given', async () => {
    const el = await open(repository());
    expect(el.querySelector('h1')!.textContent).toContain('Archivo de Bohol');
    expect(el.querySelector('.notes')!.textContent).toContain('Closed on Sundays');
    const items = Array.from(el.querySelectorAll('.sources li'));
    expect(items.map((li) => li.querySelector('a')!.getAttribute('href'))).toEqual(['/sources/s9', '/sources/s2']);
    expect(items.map((li) => li.querySelector('a')!.textContent!.trim())).toEqual(['Maribojoc baptisms', 'Loay burials']);
    expect(items[0].querySelector('.note')!.textContent).toContain('Shelf 4');
    expect(items[1].querySelector('.note')).toBeNull();
  });

  it('says when no source is held there and leaves out missing notes', async () => {
    const el = await open(repository({ untrusted: { name: 'Archivo de Bohol', notes: null, url: null }, sources: [] }));
    expect(el.textContent).toContain('No sources are held here.');
    expect(el.querySelector('.notes')).toBeNull();
    expect(el.querySelector('.rail')).toBeNull();
  });

  it('loads the repository when Try again is pressed after a failure', async () => {
    const created = RouterTestingHarness.create('/repositories/r1');
    await vi.waitFor(() => http.expectOne('/api/auth/me').flush({ userId: 'u1', userName: 'owner', role: 'editor' }));
    const harness = await created;
    const el = await loadOnTryAgain(harness, http, url, repository());
    expect(el.querySelector('h1')?.textContent).toContain('Archivo de Bohol');
  });

  it('says when the repository does not exist', async () => {
    const el = await open(null);
    expect(missingRecordNotice(el)).toEqual({
      heading: 'No such repository',
      words: 'It may have been deleted.',
      link: ['See all repositories', '/repositories'],
    });
  });

  it('names the repository in the trail', async () => {
    await open(repository());
    TestBed.tick();
    expect(TestBed.inject(PageNames).of('r1')).toBe('Archivo de Bohol');
  });

  it('edits the name and notes and shows them once saved', async () => {
    const el = await open(repository());
    findButton(el, 'Edit')!.click();
    await dialogDrawn('app-repository-dialog');
    expect(document.body.querySelector<HTMLInputElement>('#repository-name')!.value).toBe('Archivo de Bohol');
    expect(document.body.querySelector<HTMLTextAreaElement>('#repository-notes')!.value).toBe('Closed on Sundays');
    typeInto('#repository-name', 'Bohol Archive');
    document.body.querySelector<HTMLButtonElement>('app-repository-dialog button[type="submit"]')!.click();
    const put = http.expectOne(url);
    expect(put.request.method).toBe('PUT');
    expect(put.request.body).toEqual({ name: 'Bohol Archive', notes: 'Closed on Sundays', url: null });
    put.flush(null, noContent);
    (await pendingRequest(http, url)).flush(repository({ untrusted: { name: 'Bohol Archive', notes: 'Closed on Sundays', url: null } }));
    await vi.waitFor(() => {
      TestBed.tick();
      expect(el.querySelector('h1')!.textContent).toContain('Bohol Archive');
    });
  });

  it("shows the repository's link and each source's link, and edits the repository's", async () => {
    const el = await open(
      repository({
        untrusted: { name: 'Archivo de Bohol', notes: 'Closed on Sundays', url: 'https://archive.example/' },
        sources: [
          { sourceId: 's9', holdingId: 'h1', untrusted: { title: 'Maribojoc baptisms', note: 'Shelf 4', url: 'https://example.org/catalog/1' } },
          { sourceId: 's2', holdingId: 'h2', untrusted: { title: 'Loay burials', note: null, url: null } },
        ],
      }),
    );
    const header = el.querySelector('header')!;
    const headerAnchors = header.querySelectorAll('a');
    expect(headerAnchors.length).toBe(1);
    expect(headerAnchors[0].getAttribute('href')).toBe('https://archive.example/');
    expect(headerAnchors[0].textContent!.trim()).toBe('archive.example ↗');
    const items = Array.from(el.querySelectorAll('.sources li'));
    expect(items[0].querySelector('app-web-link a')!.getAttribute('href')).toBe('https://example.org/catalog/1');
    expect(items[0].querySelector('app-web-link a')!.textContent!.trim()).toBe('example.org ↗');
    expect(items[1].querySelector('app-web-link')).toBeNull();

    findButton(el, 'Edit')!.click();
    await dialogDrawn('app-repository-dialog');
    const box = document.body.querySelector<HTMLInputElement>('#repository-url')!;
    expect(box.value).toBe('https://archive.example/');
    expect(document.body.querySelector('label[for="repository-url"]')!.textContent).toContain('Link');
    typeInto('#repository-url', '');
    document.body.querySelector<HTMLButtonElement>('app-repository-dialog button[type="submit"]')!.click();
    const put = http.expectOne(url);
    expect(put.request.body).toEqual({ name: 'Archivo de Bohol', notes: 'Closed on Sundays', url: null });
    put.flush(null, noContent);
  });

  it('shows the server refusal in the dialog', async () => {
    const el = await open(repository());
    findButton(el, 'Edit')!.click();
    await dialogDrawn('app-repository-dialog');
    document.body.querySelector<HTMLButtonElement>('app-repository-dialog button[type="submit"]')!.click();
    http.expectOne(url).flush({ code: 'repository_exists', message: 'A repository with that name already exists.' }, { status: 409, statusText: 'Conflict' });
    await vi.waitFor(() => {
      TestBed.tick();
      expect(document.body.querySelector('app-repository-dialog [role="alert"]')!.textContent).toContain('A repository with that name already exists.');
    });
  });

  it('deletes a repository no source lists and opens the list', async () => {
    const el = await open(repository({ sources: [] }));
    menuItem(el, 'Delete repository')!.click();
    await dialogDrawn(confirmDialog);
    findButton(document.body.querySelector<HTMLElement>(confirmDialog)!, 'Delete')!.click();
    const request = await pendingRequest(http, url);
    expect(request.request.method).toBe('DELETE');
    request.flush(null, noContent);
    await vi.waitFor(() => expect(TestBed.inject(Router).url).toBe('/repositories'));
    (await pendingRequest(http, '/api/repositories/list?pageSize=50')).flush({ results: [], total: 0, page: 1, pageSize: 50 });
    // The list page must render once before the test ends: torn down before its first render, its list has no inputs yet.
    await vi.waitFor(() => expect(document.body.textContent).toContain('No repositories yet.'));
  });

  it('disables Delete in the menu while a source lists the repository', async () => {
    const el = await open(repository());
    const remove = openRowMenu(el).find((b) => b.textContent!.includes('Delete repository'))!;
    expect(remove.disabled).toBe(true);
    expect(remove.querySelector('.in-use')!.textContent).toContain('Remove it from its sources first.');
  });
});
