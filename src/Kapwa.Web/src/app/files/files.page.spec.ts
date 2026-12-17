import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { routes } from '../app.routes';
import { Router } from '@angular/router';
import { MediaView, SourcePageView } from '../core/models';
import { confirmDialog, dialogDrawn, findButton, hostConfirmations, noContent, typeInto } from '../testing/dialog';
import { pendingRequest } from '../testing/http';

describe('FilesPage', () => {
  let http: HttpTestingController;
  let root: HTMLElement;
  let harness: RouterTestingHarness;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter(routes)],
    }).compileComponents();
    hostConfirmations();
    http = TestBed.inject(HttpTestingController);
    harness = await RouterTestingHarness.create();
    const navigation = harness.navigateByUrl('/files');
    await vi.waitFor(() => http.expectOne('/api/auth/me').flush({ userId: 'u1', userName: 'owner', role: 'editor' }));
    await navigation;
    root = harness.routeNativeElement as HTMLElement;
  });

  const hit = (id: string, name: string | null, originalFileName: string | null, contentType: string, byteSize: number, sourceId: string, sourceTitle: string, ...repositoryNames: string[]) => ({
    id,
    sex: null,
    lifeStatus: null,
    parentPlaceId: null,
    contentType,
    byteSize,
    sourceId,
    repositoryIds: repositoryNames.map((_, i) => `r${i + 1}`),
    untrusted: { nameAsWritten: name, writtenAs: null, writtenInSourceTitle: null, originalFileName, sourceTitle, repositoryNames },
  });

  const rows = () => Array.from(root.querySelectorAll('.files tbody tr'));
  const cells = (row: Element) => Array.from(row.querySelectorAll('td')).map((c) => c.textContent!.trim());

  it('lists the files uploaded last with their name, type, size, source and repository', async () => {
    (await pendingRequest(http, '/api/files?limit=50')).flush({
      kind: 'file',
      truncated: true,
      results: [
        hit('m1', 'Burial index', 'burial index 1920.pdf', 'application/pdf', 1536, 's1', 'Burial Records', 'FamilySearch'),
        hit('m2', null, null, 'application/octet-stream', 10, 's2', 'Other', 'Archive'),
      ],
    });
    harness.detectChanges();
    expect(root.textContent).toContain('Added last');
    expect(Array.from(root.querySelectorAll('th')).map((h) => h.textContent!.trim())).toEqual(['Name', 'Type', 'Size', 'Source', 'Repository']);
    const [first, second] = rows();
    expect(cells(first)).toEqual(['Burial index', 'PDF', '1.5 KB', 'Burial Records', 'FamilySearch']);
    const [name, source] = Array.from(first.querySelectorAll('a'));
    expect(name.getAttribute('href')).toBe('/files?file=m1');
    expect(name.hasAttribute('download')).toBe(false);
    expect(source.getAttribute('href')).toBe('/sources/s1');
    expect(cells(second)[0]).toBe('Unnamed file');
    expect(cells(second)[1]).toBe('File');
    expect(root.textContent).toContain('There are more files than shown. Search to find the others.');
  });

  it('lists every repository of a file and none for a file without a holding', async () => {
    (await pendingRequest(http, '/api/files?limit=50')).flush({
      kind: 'file',
      truncated: false,
      results: [
        hit('m1', 'scan 9.png', null, 'image/png', 100, 's1', 'Burial Records', 'Alpha Library', 'Zeta Archive'),
        hit('m2', 'letter.pdf', null, 'application/pdf', 100, 's1', 'Burial Records'),
      ],
    });
    harness.detectChanges();
    expect(rows().map((row) => cells(row)[4])).toEqual(['Alpha Library, Zeta Archive', '']);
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
    expect(rows().map(cells)).toEqual([['burial.pdf', 'PDF', '100 B', 'Burial Records', 'FamilySearch']]);
  });

  it('says when no file matches', async () => {
    typeInto('#files-search', 'zzz');
    findButton(root, 'Search')!.click();
    (await pendingRequest(http, '/api/search?q=zzz&kind=file')).flush({ kind: 'file', truncated: false, results: [] });
    harness.detectChanges();
    expect(root.textContent).toContain('No files match.');
  });

  it('keeps the search in the address when a found file is opened', async () => {
    await harness.navigateByUrl('/files?q=bautismo');
    (await pendingRequest(http, '/api/search?q=bautismo&kind=file')).flush({
      kind: 'file',
      truncated: false,
      results: [hit('m1', 'Bautismo 1890', null, 'application/pdf', 100, 's1', 'Bautismos', 'FamilySearch')],
    });
    await harness.fixture.whenStable();
    harness.detectChanges();
    rows()[0].querySelector('a')!.click();
    await harness.fixture.whenStable();
    const router = TestBed.inject(Router);
    expect(router.parseUrl(router.url).queryParams).toEqual({ q: 'bautismo', file: 'm1' });
  });

  it('leads from a found file to its source without the search', async () => {
    await harness.navigateByUrl('/files?q=bautismo');
    (await pendingRequest(http, '/api/search?q=bautismo&kind=file')).flush({
      kind: 'file',
      truncated: false,
      results: [hit('m1', 'Bautismo 1890', null, 'application/pdf', 100, 's1', 'Bautismos', 'FamilySearch')],
    });
    await harness.fixture.whenStable();
    harness.detectChanges();
    expect(rows()[0].querySelectorAll('a')[1].getAttribute('href')).toBe('/sources/s1');
  });

  it('offers no upload', async () => {
    (await pendingRequest(http, '/api/files?limit=50')).flush({
      kind: 'file',
      truncated: false,
      results: [hit('m1', 'a.pdf', null, 'application/pdf', 100, 's1', 'Burial Records', 'FamilySearch')],
    });
    harness.detectChanges();
    expect(root.querySelector('input[type=file]')).toBeNull();
  });

  describe('the file sheet', () => {
    const familySearch = { id: 'h1', repositoryId: 'r1', untrusted: { repositoryName: 'FamilySearch', note: null, url: null } };
    const parishOffice = { id: 'h2', repositoryId: 'r2', untrusted: { repositoryName: 'Parish office', note: null, url: null } };
    const file = (id: string, sourceId: string, name: string, originalFileName: string, holdingIds: string[] = [], notes: string | null = null): MediaView => ({
      mediaId: id,
      citationId: null,
      citationHoldingId: null,
      sourceId,
      holdingIds,
      contentType: 'application/pdf',
      byteSize: 100,
      sha256: id,
      untrusted: { name, originalFileName, notes },
    });
    const source = (id: string, title: string, files: MediaView[]): SourcePageView => ({
      id,
      version: 1,
      untrusted: { title, notes: null },
      holdings: [familySearch, parishOffice],
      files,
      citations: [],
    });
    const listed = [
      hit('m1', 'Burial index', 'index.pdf', 'application/pdf', 100, 's1', 'Burial Records', 'FamilySearch'),
      hit('m2', 'letter.pdf', 'letter.pdf', 'application/pdf', 100, 's2', 'Letters'),
    ];
    const s1 = () => source('s1', 'Burial Records', [file('m1', 's1', 'Burial index', 'index.pdf', ['h1'], 'From the film.')]);
    const s2 = () => source('s2', 'Letters', [file('m2', 's2', 'letter.pdf', 'letter.pdf')]);
    const sheet = () => document.body.querySelector<HTMLElement>('.file-sheet');
    const nameBox = () => sheet()!.querySelector<HTMLInputElement>('input.name-box')!;
    const fileParam = () => TestBed.inject(Router).parseUrl(TestBed.inject(Router).url).queryParams['file'] ?? null;

    async function list(results = listed): Promise<void> {
      (await pendingRequest(http, '/api/files?limit=50')).flush({ kind: 'file', truncated: false, results });
      harness.detectChanges();
    }

    async function settle(): Promise<void> {
      await harness.fixture.whenStable();
      harness.detectChanges();
    }

    it('opens a file from its name, loading its source, and keeps it in the URL', async () => {
      await list();
      rows()[0].querySelector('a')!.click();
      await settle();
      expect(fileParam()).toBe('m1');
      (await pendingRequest(http, '/api/sources/s1')).flush(s1());
      await dialogDrawn('.file-sheet');
      await vi.waitFor(() => expect(nameBox().value).toBe('Burial index'));
      expect(sheet()!.querySelector('[hlmSheetTitle]')!.textContent!.trim()).toBe('Burial index');
      expect(sheet()!.querySelector('button[aria-label="Next file"]')).toBeNull();
      expect(sheet()!.querySelector<HTMLTextAreaElement>('textarea.notes-box')!.value).toBe('From the film.');
      expect(sheet()!.querySelector('.uploaded-as')!.textContent!.trim()).toBe('Uploaded as index.pdf');
      const boxes = Array.from(sheet()!.querySelectorAll<HTMLButtonElement>('.file-holdings [role="checkbox"]'));
      expect(boxes.map((box) => box.getAttribute('aria-checked'))).toEqual(['true', 'false']);
    });

    it('opens a linked file on another source, loading that source', async () => {
      await list();
      await harness.navigateByUrl('/files?file=m2');
      (await pendingRequest(http, '/api/sources/s2')).flush(s2());
      await dialogDrawn('.file-sheet');
      await vi.waitFor(() => {
        harness.detectChanges();
        expect(nameBox().value).toBe('letter.pdf');
      });
      expect(sheet()!.querySelector('.uploaded-as')).toBeNull();
    });

    it('renames a file, then loads the list and its source again', async () => {
      await list();
      await harness.navigateByUrl('/files?file=m1');
      (await pendingRequest(http, '/api/sources/s1')).flush(s1());
      await dialogDrawn('.file-sheet');
      await vi.waitFor(() => expect(nameBox().value).toBe('Burial index'));
      nameBox().value = 'Burial index, 1920';
      nameBox().dispatchEvent(new Event('input'));
      nameBox().dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter' }));
      const put = await pendingRequest(http, '/api/media/m1');
      expect(put.request.body).toEqual({ name: 'Burial index, 1920', notes: 'From the film.', holdingIds: ['h1'] });
      put.flush(null, noContent);
      const renamedFile = file('m1', 's1', 'Burial index, 1920', 'index.pdf', ['h1'], 'From the film.');
      (await pendingRequest(http, '/api/sources/s1')).flush(source('s1', 'Burial Records', [renamedFile]));
      (await pendingRequest(http, '/api/files?limit=50')).flush({
        kind: 'file',
        truncated: false,
        results: [hit('m1', 'Burial index, 1920', 'index.pdf', 'application/pdf', 100, 's1', 'Burial Records', 'FamilySearch'), listed[1]],
      });
      await settle();
      expect(cells(rows()[0])[0]).toBe('Burial index, 1920');
    });

    it('keeps a renamed file open when it drops out of the list, so its notes can still be saved', async () => {
      await list();
      await harness.navigateByUrl('/files?file=m1');
      (await pendingRequest(http, '/api/sources/s1')).flush(s1());
      await dialogDrawn('.file-sheet');
      await vi.waitFor(() => expect(nameBox().value).toBe('Burial index'));
      nameBox().value = 'Register';
      nameBox().dispatchEvent(new Event('input'));
      nameBox().dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter' }));
      (await pendingRequest(http, '/api/media/m1')).flush(null, noContent);
      (await pendingRequest(http, '/api/sources/s1')).flush(source('s1', 'Burial Records', [file('m1', 's1', 'Register', 'index.pdf', ['h1'], 'From the film.')]));
      (await pendingRequest(http, '/api/files?limit=50')).flush({ kind: 'file', truncated: false, results: [listed[1]] });
      await settle();
      expect(rows().map((row) => cells(row)[0])).toEqual(['letter.pdf']);
      expect(fileParam()).toBe('m1');
      expect(nameBox().value).toBe('Register');

      const notes = sheet()!.querySelector<HTMLTextAreaElement>('textarea.notes-box')!;
      notes.value = 'From the film, reel 2.';
      notes.dispatchEvent(new Event('input'));
      notes.dispatchEvent(new Event('blur'));
      const put = await pendingRequest(http, '/api/media/m1');
      expect(put.request.body).toEqual({ name: 'Register', notes: 'From the film, reel 2.', holdingIds: ['h1'] });
      put.flush(null, noContent);
      (await pendingRequest(http, '/api/sources/s1')).flush(source('s1', 'Burial Records', [file('m1', 's1', 'Register', 'index.pdf', ['h1'], 'From the film, reel 2.')]));
      (await pendingRequest(http, '/api/files?limit=50')).flush({ kind: 'file', truncated: false, results: [listed[1]] });
      await settle();
      expect(fileParam()).toBe('m1');
    });

    it('removes a file after naming its source, and closes once the list no longer holds it', async () => {
      await list();
      await harness.navigateByUrl('/files?file=m1');
      (await pendingRequest(http, '/api/sources/s1')).flush(s1());
      await dialogDrawn('.file-sheet');
      await vi.waitFor(() => expect(nameBox().value).toBe('Burial index'));
      sheet()!.querySelector<HTMLButtonElement>('button.sheet-remove')!.click();
      await dialogDrawn(confirmDialog);
      const dialog = document.body.querySelector(confirmDialog)!;
      expect(dialog.textContent).toContain('Remove Burial index from Burial Records?');
      findButton(dialog, 'Remove')!.click();
      (await pendingRequest(http, '/api/media/m1')).flush(null, noContent);
      (await pendingRequest(http, '/api/sources/s1')).flush(source('s1', 'Burial Records', []));
      (await pendingRequest(http, '/api/files?limit=50')).flush({ kind: 'file', truncated: false, results: [listed[1]] });
      await vi.waitFor(async () => {
        await settle();
        expect(sheet()).toBeNull();
        expect(fileParam()).toBeNull();
      });
      expect(rows().length).toBe(1);
    });

    it('opens nothing for a file the list does not hold', async () => {
      await harness.navigateByUrl('/files?file=gone');
      await list();
      await settle();
      http.expectNone('/api/sources/s1');
      expect(sheet()).toBeNull();
      await vi.waitFor(() => expect(fileParam()).toBeNull());
    });

    it('opens a file a new search finds when the address names both', async () => {
      await list();
      await harness.navigateByUrl('/files?file=m1');
      (await pendingRequest(http, '/api/sources/s1')).flush(s1());
      await dialogDrawn('.file-sheet');
      await vi.waitFor(() => expect(nameBox().value).toBe('Burial index'));
      await harness.navigateByUrl('/files?q=regi&file=m9');
      const search = await pendingRequest(http, '/api/search?q=regi&kind=file');
      await vi.waitFor(() => {
        harness.detectChanges();
        expect(sheet()).toBeNull();
      });
      await settle();
      expect(fileParam()).toBe('m9');
      search.flush({ kind: 'file', truncated: false, results: [hit('m9', 'Register scan', null, 'application/pdf', 100, 's9', 'Register')] });
      await settle();
      (await pendingRequest(http, '/api/sources/s9')).flush(source('s9', 'Register', [file('m9', 's9', 'Register scan', 'scan.pdf')]));
      await dialogDrawn('.file-sheet');
      await vi.waitFor(() => {
        harness.detectChanges();
        expect(nameBox().value).toBe('Register scan');
      });
      expect(fileParam()).toBe('m9');
    });
  });
});
