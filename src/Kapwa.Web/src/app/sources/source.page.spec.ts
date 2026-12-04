import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { SourcePage } from './source.page';
import { CitationListItem, SourcePageView } from '../core/models';
import { PageNames } from '../core/page-names';
import { dialogDrawn, findButton, noContent, typeInto } from '../testing/dialog';
import { pendingRequest } from '../testing/http';

const url = '/api/sources/s1';

function citation(id: string, locator: Partial<CitationListItem['untrusted']>, names: string[] = []): CitationListItem {
  return {
    citationId: id,
    sourceId: 's1',
    folioSide: null,
    createdAt: '2026-01-01T00:00:00Z',
    untrusted: { sourceTitle: 'Maribojoc baptisms', book: null, folio: null, entryNumber: null, film: null, imageNumber: null, names, ...locator },
  };
}

function source(overrides: Partial<SourcePageView> = {}): SourcePageView {
  return {
    id: 's1',
    version: 1,
    derivedFromSourceId: null,
    untrusted: { title: 'Maribojoc baptisms', repositoryName: 'Diocese of Tagbilaran', notes: 'Bound volume' },
    citations: [
      citation('c9', { folio: '10', entryNumber: '12' }, ['Ana Reyes', 'Jose Reyes']),
      citation('c2', {}),
      citation('c5', { folio: '9', entryNumber: '3' }),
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

  it('shows a source with its repository, notes and citations in the order given', async () => {
    const el = await open(source());
    expect(el.querySelector('h1')!.textContent).toContain('Maribojoc baptisms');
    expect(el.querySelector('.repository')!.textContent).toContain('Diocese of Tagbilaran');
    expect(el.querySelector('.notes')!.textContent).toContain('Bound volume');
    expect(el.textContent).toContain('3 citations');
    const links = Array.from(el.querySelectorAll('.citations a'));
    expect(links.map((a) => a.getAttribute('href'))).toEqual(['/citations/c9', '/citations/c2', '/citations/c5']);
    expect(links.map((a) => a.textContent!.trim())).toEqual(['folio 10 · entry 12', 'No locator', 'folio 9 · entry 3']);
    expect(el.querySelector('.citations li .names')!.textContent!.trim()).toBe('Ana Reyes, Jose Reyes');
  });

  it('leaves out the repository and notes a source does not have, and says when it has no citations', async () => {
    const el = await open(source({ untrusted: { title: 'Maribojoc baptisms', repositoryName: null, notes: null }, citations: [] }));
    expect(el.querySelector('.repository')).toBeNull();
    expect(el.querySelector('.notes')).toBeNull();
    expect(el.textContent).toContain('No citations.');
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
    expect(put.request.body).toEqual({ title: 'Maribojoc burials', notes: 'Bound volume' });
    put.flush(null, noContent);
    (await pendingRequest(http, url)).flush(source({ untrusted: { title: 'Maribojoc burials', repositoryName: null, notes: 'Bound volume' } }));
    await vi.waitFor(() => {
      TestBed.tick();
      expect(el.querySelector('h1')!.textContent).toContain('Maribojoc burials');
    });
  });
});
