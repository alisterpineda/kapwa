import { CitationTableItem, CitationTableResult } from '../core/models';
import { clearOverlays, findButton, openMenuFrom, typeInto } from '../testing/dialog';
import { openRequest } from '../testing/http';
import { address, openListPage } from '../testing/list-page';
import { citationsColumnsKey } from './citations.page';

const citation = (id: string, sourceTitle: string, more: Partial<CitationTableItem> = {}): CitationTableItem => ({
  id,
  sourceId: 's1',
  date: { normalized: '1880-05-01', sortDate: '1880-05-01', sortDateEnd: null, qualifier: 'exact', calendar: 'gregorian' },
  nameCount: 2,
  isPrivate: false,
  unlinkedCount: 1,
  imageCount: 1,
  addedAt: '2026-12-01T10:00:00Z',
  untrusted: { sourceTitle, locator: 'f. 12v', names: ['Al Reyes', 'Padre Jose'] },
  ...more,
});

const page = (results: CitationTableItem[], more: Partial<CitationTableResult> = {}): CitationTableResult => ({
  results,
  total: results.length,
  page: 1,
  pageSize: 50,
  ...more,
});

const titles = (root: HTMLElement) => Array.from(root.querySelectorAll('.citations tbody a')).map((a) => a.textContent!.trim());
const headers = (root: HTMLElement) => Array.from(root.querySelectorAll('.citations th')).map((th) => th.textContent!.trim());
const openCitationsPage = (url: string, role = 'editor') => openListPage<CitationTableResult>(url, '/api/citations/list', role);

describe('CitationsPage', () => {
  beforeEach(() => localStorage.removeItem(citationsColumnsKey));
  afterEach(() => clearOverlays());

  it('lists newest citations first with default columns and leads to a new one', async () => {
    const { root, answer } = await openCitationsPage('/citations');
    const params = await answer(page([citation('c1', 'Baptism register')]));
    expect(params).toEqual({ pageSize: '50' });
    expect(titles(root)).toEqual(['Baptism register']);
    expect(headers(root)).toEqual(['Source', 'Where', 'Date', 'Names', 'Unlinked']);
    expect(root.querySelector('.citations tbody a')?.getAttribute('href')).toBe('/citations/c1');
    expect(root.querySelector('.range')?.textContent?.trim()).toBe('1–1 of 1 citation');
    const add = Array.from(root.querySelectorAll('a')).find((a) => a.textContent?.trim() === 'New citation');
    expect(add?.getAttribute('href')).toBe('/citations/new');
  });

  it('shows a Private badge on a private citation', async () => {
    const { root, answer } = await openCitationsPage('/citations');
    await answer(page([citation('c1', 'Family letters', { isPrivate: true }), citation('c2', 'Baptism register')]));
    expect(Array.from(root.querySelectorAll('.citations tbody tr')).map((tr) => tr.querySelector('td:first-child [hlmBadge]')?.textContent?.trim() ?? null)).toEqual(['Private', null]);
  });

  it('shows empty states for no citations and no matches', async () => {
    const { root, answer } = await openCitationsPage('/citations');
    await answer(page([]));
    expect(root.textContent).toContain('No citations yet.');

    const box = root.querySelector('#citations-search') as HTMLInputElement;
    typeInto('#citations-search', 'missing');
    box.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', bubbles: true }));
    await answer(page([]));
    expect(root.textContent).toContain('No citations match');
    expect(findButton(root, 'Clear search and filters')).toBeTruthy();
  });

  it('sorts by column header, toggles optional columns and persists them', async () => {
    const { harness, root, answer } = await openCitationsPage('/citations');
    await answer(page([citation('c1', 'Baptism register')]));

    findButton(root, 'Date')!.click();
    expect(await answer(page([citation('c1', 'Baptism register')]))).toEqual({ sort: 'date', pageSize: '50' });
    expect(address()).toEqual({ sort: 'date' });

    openMenuFrom(findButton(root, 'Columns')!);
    findButton(document.body, 'Images')!.click();
    harness.detectChanges();
    expect(headers(root)).toEqual(['Source', 'Where', 'Date', 'Names', 'Unlinked', 'Images']);
    expect(JSON.parse(localStorage.getItem(citationsColumnsKey)!)).toContain('images');
  });

  it('adds a source filter chip, loads options, and does not show stale source options when switching to repository', async () => {
    const { http, harness, root, answer } = await openCitationsPage('/citations');
    await answer(page([citation('c1', 'Baptism register')]));

    const offered = openMenuFrom(findButton(root, 'Filter')!);
    offered.find((b) => b.textContent!.trim() === 'Source')!.click();
    await new Promise((r) => setTimeout(r, 250));
    harness.detectChanges();

    const optReq = await openRequest(http, (r) => r.url === '/api/citations/list/sources');
    optReq.flush({ options: [{ id: 's1', count: 3, untrusted: { label: 'Baptism register' } }] });
    await harness.fixture.whenStable();
    harness.detectChanges();

    const label = Array.from(document.body.querySelectorAll('ul[aria-label="Sources"] label')).find((l) => l.textContent?.includes('Baptism register'));
    expect(label).toBeTruthy();
    (label as HTMLElement).click();
    expect(await answer(page([citation('c1', 'Baptism register')]))).toEqual({ source: 's1', pageSize: '50' });
    expect(address()).toEqual({ source: 's1' });

    // Switching immediately to Repository must show loading rather than stale Source options.
    const nextOffered = openMenuFrom(findButton(root, 'Filter')!);
    nextOffered.find((b) => b.textContent!.trim() === 'Repository')!.click();
    await new Promise((r) => setTimeout(r, 20));
    harness.detectChanges();
    expect(document.body.textContent).toContain('Loading repositories…');
    expect(document.body.querySelector('ul[aria-label="Repositories"]')).toBeNull();
  });

  it('cancels a pending search debounce when destroyed', async () => {
    const { harness, answer } = await openCitationsPage('/citations');
    await answer(page([citation('c1', 'Baptism register')]));

    typeInto('#citations-search', 'baptism');
    harness.fixture.destroy();
    await new Promise((r) => setTimeout(r, 350));
    expect(address()).toEqual({});
  });
});
