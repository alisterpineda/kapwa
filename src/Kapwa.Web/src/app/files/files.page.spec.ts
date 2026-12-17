import { FileTableItem, FileTableResult } from '../core/models';
import { clearOverlays, findButton, typeInto } from '../testing/dialog';
import { openRequest } from '../testing/http';
import { address, openListPage } from '../testing/list-page';
import { filesColumnsKey } from './files.page';

const file = (id: string, name: string | null, more: Partial<FileTableItem> = {}): FileTableItem => ({
  id,
  sourceId: 's1',
  contentType: 'application/pdf',
  byteSize: 2048,
  uploadedAt: '2026-12-01T10:00:00Z',
  repositoryIds: ['r1'],
  untrusted: {
    name,
    originalFileName: 'scan.pdf',
    sourceTitle: 'Baptism register',
    repositoryNames: ['FamilySearch'],
  },
  ...more,
});

const page = (results: FileTableItem[], more: Partial<FileTableResult> = {}): FileTableResult => ({
  results,
  total: results.length,
  page: 1,
  pageSize: 50,
  facets: { type: { jpeg: 0, png: 0, webp: 0, tiff: 0, pdf: results.length, zip: 0, other: 0 } },
  ...more,
});

const headers = (root: HTMLElement) => Array.from(root.querySelectorAll('.files th')).map((th) => th.textContent!.trim());
const openFilesPage = (url: string, role = 'editor') => openListPage<FileTableResult>(url, '/api/files/list', role);

describe('FilesPage', () => {
  beforeEach(() => localStorage.removeItem(filesColumnsKey));
  afterEach(() => clearOverlays());

  it('lists newest uploaded files first with default columns and Type facet filter', async () => {
    const { root, answer } = await openFilesPage('/files');
    const params = await answer(page([file('f1', 'Register scan')]));
    expect(params).toEqual({ pageSize: '50' });
    expect(headers(root)).toEqual(['Name', 'Type', 'Size', 'Source', 'Repository', 'Uploaded']);
    expect(root.querySelector('.range')?.textContent?.trim()).toBe('1–1 of 1 file');
    expect(root.querySelector('[aria-label="Filter by type"]')).not.toBeNull();
  });

  it('keeps ?q= beside ?file= when opening a file from a searched list', async () => {
    const { http, root, answer } = await openFilesPage('/files?q=scan');
    expect(await answer(page([file('f1', 'Register scan')]))).toEqual({ q: 'scan', pageSize: '50' });

    const fileLink = root.querySelector('.files tbody tr td:first-child a') as HTMLAnchorElement;
    fileLink.click();
    const sourceReq = await openRequest(http, (r) => r.url === '/api/sources/s1');
    sourceReq.flush({
      id: 's1',
      version: 1,
      date: null,
      untrusted: { title: 'Baptism register', notes: null },
      holdings: [],
      files: [],
      citations: [],
    });
    expect(address()).toEqual({ q: 'scan', file: 'f1' });
  });

  it('sorts and searches files', async () => {
    const { root, answer } = await openFilesPage('/files');
    await answer(page([file('f1', 'Register scan')]));

    findButton(root, 'Size')!.click();
    expect(await answer(page([file('f1', 'Register scan')]))).toEqual({ sort: 'size', pageSize: '50' });

    const box = root.querySelector('#files-search') as HTMLInputElement;
    typeInto('#files-search', 'missing');
    box.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', bubbles: true }));
    expect(await answer(page([]))).toEqual({ q: 'missing', sort: 'size', pageSize: '50' });
    expect(root.textContent).toContain('No files match');
  });
});
