import { SourceTableItem, SourceTableResult } from '../core/models';
import { clearOverlays, findButton, openMenuFrom } from '../testing/dialog';
import { address, openListPage } from '../testing/list-page';
import { sourcesColumnsKey } from './sources.page';

const source = (id: string, title: string, more: Partial<SourceTableItem> = {}): SourceTableItem => ({
  id,
  date: { normalized: '1880', sortDate: '1880-01-01', sortDateEnd: null, qualifier: 'exact', calendar: 'gregorian' },
  repositoryCount: 2,
  citationCount: 4,
  fileCount: 1,
  addedAt: '2026-12-01T10:00:00Z',
  isPrivate: false,
  untrusted: { title },
  ...more,
});

const page = (results: SourceTableItem[], more: Partial<SourceTableResult> = {}): SourceTableResult => ({
  results,
  total: results.length,
  page: 1,
  pageSize: 50,
  showsFiles: true,
  ...more,
});

const headers = (root: HTMLElement) => Array.from(root.querySelectorAll('.sources th')).map((th) => th.textContent!.trim());
const titles = (root: HTMLElement) => Array.from(root.querySelectorAll('.sources tbody a')).map((a) => a.textContent!.trim());
const openSourcesPage = (url: string, role = 'editor') => openListPage<SourceTableResult>(url, '/api/sources/list', role);

describe('SourcesPage', () => {
  beforeEach(() => localStorage.removeItem(sourcesColumnsKey));
  afterEach(() => clearOverlays());

  it('lists newest sources first with default columns and sorts by title', async () => {
    const { root, answer } = await openSourcesPage('/sources');
    const params = await answer(page([source('s1', 'Baptism register')]));
    expect(params).toEqual({ pageSize: '50' });
    expect(headers(root)).toEqual(['Title', 'Date', 'Repositories', 'Citations', 'Files']);
    expect(titles(root)).toEqual(['Baptism register']);

    findButton(root, 'Title')!.click();
    expect(await answer(page([source('s1', 'Baptism register')]))).toEqual({ sort: 'title', pageSize: '50' });
    expect(address()).toEqual({ sort: 'title' });
  });

  it('shows a Private badge on a private source', async () => {
    const { root, answer } = await openSourcesPage('/sources');
    await answer(page([source('s1', 'Family letters', { isPrivate: true }), source('s2', 'Baptism register')]));
    expect(Array.from(root.querySelectorAll('.sources tbody tr')).map((tr) => tr.querySelector('td:first-child [hlmBadge]')?.textContent?.trim() ?? null)).toEqual(['Private', null]);
  });

  it('hides the Files column and filter when the audience cannot read source files', async () => {
    const { root, answer } = await openSourcesPage('/sources', 'viewer');
    await answer(page([source('s1', 'Baptism register', { fileCount: null })], { showsFiles: false }));
    expect(headers(root)).toEqual(['Title', 'Date', 'Repositories', 'Citations']);
    const offered = openMenuFrom(findButton(root, 'Filter')!);
    expect(offered.map((b) => b.textContent!.trim())).not.toContain('Files');
  });

  it('recovers when a shared link sorts or filters by files for an audience without source files', async () => {
    const { root, answer } = await openSourcesPage('/sources?sort=files&files=has', 'viewer');
    expect(await answer(null, 400)).toEqual({ files: 'has', sort: 'files', pageSize: '50' });
    expect(await answer(page([source('s1', 'Baptism register', { fileCount: null })], { showsFiles: false }))).toEqual({ pageSize: '50' });
    expect(address()).toEqual({});
    expect(titles(root)).toEqual(['Baptism register']);
  });
});
