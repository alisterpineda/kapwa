import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { routes } from '../app.routes';
import { findButton, typeInto } from '../testing/dialog';
import { pendingRequest } from '../testing/http';

describe('FilesPage', () => {
  let http: HttpTestingController;
  let root: HTMLElement;
  let harness: RouterTestingHarness;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter(routes)],
    }).compileComponents();
    http = TestBed.inject(HttpTestingController);
    harness = await RouterTestingHarness.create();
    const navigation = harness.navigateByUrl('/files');
    await vi.waitFor(() => http.expectOne('/api/auth/me').flush({ userId: 'u1', userName: 'owner' }));
    await navigation;
    root = harness.routeNativeElement as HTMLElement;
  });

  const hit = (id: string, name: string | null, caption: string | null, contentType: string, byteSize: number, sourceId: string, sourceTitle: string, repositoryName: string) => ({
    id,
    sex: null,
    livingStatus: null,
    parentPlaceId: null,
    contentType,
    byteSize,
    sourceId,
    repositoryId: 'r1',
    untrusted: { nameAsWritten: name, writtenAs: null, writtenInSourceTitle: null, caption, sourceTitle, repositoryName },
  });

  const rows = () => Array.from(root.querySelectorAll('.files tbody tr'));
  const cells = (row: Element) => Array.from(row.querySelectorAll('td')).map((c) => c.textContent!.trim());

  it('lists the files uploaded last with their caption, type, size, source and repository', async () => {
    (await pendingRequest(http, '/api/files?limit=50')).flush({
      kind: 'file',
      truncated: true,
      results: [
        hit('m1', 'burial index 1920.pdf', 'Burial index', 'application/pdf', 1536, 's1', 'Burial Records', 'FamilySearch'),
        hit('m2', null, null, 'application/octet-stream', 10, 's2', 'Other', 'Archive'),
      ],
    });
    harness.detectChanges();
    expect(root.textContent).toContain('Added last');
    expect(Array.from(root.querySelectorAll('th')).map((h) => h.textContent!.trim())).toEqual(['Name', 'Caption', 'Type', 'Size', 'Source', 'Repository']);
    const [first, second] = rows();
    expect(cells(first)).toEqual(['burial index 1920.pdf', 'Burial index', 'PDF', '1.5 KB', 'Burial Records', 'FamilySearch']);
    const [name, source] = Array.from(first.querySelectorAll('a'));
    expect(name.getAttribute('href')).toBe('/api/media/m1');
    expect(name.getAttribute('download')).toBe('burial index 1920.pdf');
    expect(source.getAttribute('href')).toBe('/sources/s1');
    expect(cells(second)[0]).toBe('Unnamed file');
    expect(cells(second)[2]).toBe('File');
    expect(second.querySelector('a')!.getAttribute('download')).toBe('');
    expect(root.textContent).toContain('There are more files than shown. Search to find the others.');
  });

  it('says when there are no files yet', async () => {
    (await pendingRequest(http, '/api/files?limit=50')).flush({ kind: 'file', truncated: false, results: [] });
    harness.detectChanges();
    expect(root.textContent).toContain('No files yet.');
  });

  it('says when the files uploaded last could not be loaded', async () => {
    (await pendingRequest(http, '/api/files?limit=50')).flush(null, { status: 500, statusText: 'Server Error' });
    harness.detectChanges();
    expect(root.textContent).toContain('Could not load the files. Try again.');
  });

  it('lists the files a search finds', async () => {
    typeInto('#files-search', 'burial');
    findButton(root, 'Search')!.click();
    (await pendingRequest(http, '/api/search?q=burial&kind=file')).flush({
      kind: 'file',
      truncated: false,
      results: [hit('m1', 'burial.pdf', null, 'application/pdf', 100, 's1', 'Burial Records', 'FamilySearch')],
    });
    harness.detectChanges();
    expect(rows().map(cells)).toEqual([['burial.pdf', '', 'PDF', '100 B', 'Burial Records', 'FamilySearch']]);
  });

  it('says when no file matches', async () => {
    typeInto('#files-search', 'zzz');
    findButton(root, 'Search')!.click();
    (await pendingRequest(http, '/api/search?q=zzz&kind=file')).flush({ kind: 'file', truncated: false, results: [] });
    harness.detectChanges();
    expect(root.textContent).toContain('No files match.');
  });

  it('offers no upload and no remove', async () => {
    (await pendingRequest(http, '/api/files?limit=50')).flush({
      kind: 'file',
      truncated: false,
      results: [hit('m1', 'a.pdf', null, 'application/pdf', 100, 's1', 'Burial Records', 'FamilySearch')],
    });
    harness.detectChanges();
    expect(root.querySelector('input[type=file]')).toBeNull();
    expect(Array.from(root.querySelectorAll('button')).map((b) => b.textContent!.trim())).toEqual(['Search']);
  });
});
