import { RepositoryTableItem, RepositoryTableResult } from '../core/models';
import { clearOverlays, findButton, openMenuFrom } from '../testing/dialog';
import { address, openListPage } from '../testing/list-page';
import { repositoriesColumnsKey } from './repositories.page';

const repo = (id: string, name: string, more: Partial<RepositoryTableItem> = {}): RepositoryTableItem => ({
  id,
  sourceCount: 3,
  addedAt: '2026-12-01T10:00:00Z',
  untrusted: { name, url: 'https://familysearch.org' },
  ...more,
});

const page = (results: RepositoryTableItem[], more: Partial<RepositoryTableResult> = {}): RepositoryTableResult => ({
  results,
  total: results.length,
  page: 1,
  pageSize: 50,
  ...more,
});

const headers = (root: HTMLElement) => Array.from(root.querySelectorAll('.repositories th')).map((th) => th.textContent!.trim());
const openRepositoriesPage = (url: string, role = 'editor') => openListPage<RepositoryTableResult>(url, '/api/repositories/list', role);

describe('RepositoriesPage', () => {
  beforeEach(() => localStorage.removeItem(repositoriesColumnsKey));
  afterEach(() => clearOverlays());

  it('lists newest repositories first with default columns and safe web link', async () => {
    const { root, answer } = await openRepositoriesPage('/repositories');
    const params = await answer(page([repo('r1', 'FamilySearch')]));
    expect(params).toEqual({ pageSize: '50' });
    expect(headers(root)).toEqual(['Name', 'Link', 'Sources']);
    expect(root.querySelector('app-web-link a')?.getAttribute('href')).toBe('https://familysearch.org');
    expect(root.querySelector('.range')?.textContent?.trim()).toBe('1–1 of 1 repository');
  });

  it('adds a presence filter and sorts by sources', async () => {
    const { root, answer } = await openRepositoriesPage('/repositories');
    await answer(page([repo('r1', 'FamilySearch')]));

    const offered = openMenuFrom(findButton(root, 'Filter')!);
    offered.find((b) => b.textContent!.trim() === 'Link')!.click();
    expect(await answer(page([repo('r1', 'FamilySearch')]))).toEqual({ link: 'has', pageSize: '50' });
    expect(address()).toEqual({ link: 'has' });

    findButton(root, 'Sources')!.click();
    expect(await answer(page([repo('r1', 'FamilySearch')]))).toEqual({ link: 'has', sort: 'sources', pageSize: '50' });
  });
});
