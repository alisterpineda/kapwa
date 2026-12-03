import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Router, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { routes } from '../app.routes';
import { findButton } from '../testing/dialog';

describe('NewEntryPage', () => {
  let http: HttpTestingController;
  let root: HTMLElement;
  let harness: RouterTestingHarness;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter(routes)],
    }).compileComponents();
    http = TestBed.inject(HttpTestingController);
    harness = await RouterTestingHarness.create();
    const navigation = harness.navigateByUrl('/citations/new');
    await vi.waitFor(() => http.expectOne('/api/auth/me').flush({ userId: 'u1', userName: 'owner' }));
    await navigation;
    root = harness.routeNativeElement as HTMLElement;
  });

  function type(selector: string, text: string): void {
    const input = root.querySelector<HTMLInputElement>(selector)!;
    input.value = text;
    input.dispatchEvent(new Event('input'));
  }

  function pickFile(file: File): void {
    const input = root.querySelector<HTMLInputElement>('#entry-image')!;
    Object.defineProperty(input, 'files', { value: { item: () => file, length: 1 }, configurable: true });
    input.dispatchEvent(new Event('change'));
  }

  function typeLocators(): void {
    type('#citation-film', '1234');
    type('#citation-image-number', '57');
    type('#citation-entry-number', '112');
  }

  function save(): void {
    root.querySelector<HTMLButtonElement>('button[type="submit"]')!.click();
    harness.detectChanges();
  }

  async function chooseFoundSource(): Promise<void> {
    type('#source-picker-search', 'marib');
    findButton(root, 'Search')!.click();
    http.expectOne((r) => r.url === '/api/search' && r.params.get('q') === 'marib' && r.params.get('kind') === 'source').flush({
      kind: 'source',
      truncated: false,
      results: [{ id: 's1', sex: null, livingStatus: null, parentPlaceId: null, untrusted: { nameAsWritten: 'Maribojoc baptisms', writtenAs: null, writtenInSourceTitle: null } }],
    });
    harness.detectChanges();
    root.querySelector<HTMLButtonElement>('button.hit')!.click();
    harness.detectChanges();
  }

  async function redirectedToCitation(id: string, search = ''): Promise<void> {
    await vi.waitFor(() => http.expectOne('/api/auth/me').flush({ userId: 'u1', userName: 'owner' }));
    await vi.waitFor(() => expect(TestBed.inject(Router).url).toBe(`/citations/${id}${search}`));
  }

  it('creates the entry under a found source, uploads its image and opens its page', async () => {
    await chooseFoundSource();
    typeLocators();
    const file = new File([new Uint8Array([1, 2, 3])], 'page.png', { type: 'image/png' });
    pickFile(file);
    save();
    const post = http.expectOne('/api/citations');
    expect(post.request.method).toBe('POST');
    expect(post.request.body.sourceId).toBe('s1');
    expect('source' in post.request.body).toBe(false);
    expect(post.request.body.citation).toEqual({ film: '1234', imageNumber: '57', entryNumber: '112' });
    expect(root.querySelector<HTMLButtonElement>('button[type="submit"]')!.disabled).toBe(true);
    post.flush({ id: 'c9', sourceId: 's1' });
    const upload = http.expectOne('/api/citations/c9/media');
    expect(upload.request.method).toBe('POST');
    expect(upload.request.body).toBe(file);
    upload.flush({ id: 'm1', created: true });
    await redirectedToCitation('c9');
  });

  it('creates the entry under a new source with no image', async () => {
    findButton(root, 'New source')!.click();
    harness.detectChanges();
    type('#source-title', 'Libro de bautismos');
    typeLocators();
    save();
    const post = http.expectOne('/api/citations');
    expect(post.request.body.source).toEqual({ title: 'Libro de bautismos' });
    expect('sourceId' in post.request.body).toBe(false);
    const citation = post.request.body.citation;
    for (const key of ['folioSide', 'accessDate', 'book']) {
      expect(key in citation).toBe(false);
    }
    expect(Object.values(citation)).not.toContain('');
    post.flush({ id: 'c9', sourceId: 's2' });
    http.expectNone('/api/citations/c9/media');
    await redirectedToCitation('c9');
  });

  it('opens the entry and says so when only the image is refused', async () => {
    await chooseFoundSource();
    typeLocators();
    pickFile(new File([new Uint8Array([1])], 'page.png', { type: 'image/png' }));
    save();
    http.expectOne('/api/citations').flush({ id: 'c9', sourceId: 's1' });
    http
      .expectOne('/api/citations/c9/media')
      .flush({ code: 'unsupported_media_type', message: 'No.' }, { status: 400, statusText: 'Bad Request' });
    await redirectedToCitation('c9', '?imageFailed=1');
  });

  it("shows the server's message and stays when the entry is refused", async () => {
    await chooseFoundSource();
    typeLocators();
    save();
    http
      .expectOne('/api/citations')
      .flush({ code: 'citation_exists', message: 'That entry exists.' }, { status: 400, statusText: 'Bad Request' });
    await harness.fixture.whenStable();
    harness.detectChanges();
    expect(root.querySelector('[hlmAlert]')?.textContent).toContain('That entry exists.');
    expect(TestBed.inject(Router).url).toBe('/citations/new');
    expect(root.querySelector<HTMLButtonElement>('button[type="submit"]')!.disabled).toBe(false);
  });
});
