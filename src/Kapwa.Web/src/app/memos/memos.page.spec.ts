import { TestBed } from '@angular/core/testing';
import { Router } from '@angular/router';
import { formatDate } from '../core/dates';
import { MemoTableItem, MemoTableResult } from '../core/models';
import { clearOverlays, dialogDrawn, findButton, typeInto } from '../testing/dialog';
import { address, openListPage } from '../testing/list-page';
import { memoItem } from '../testing/memo';
import { memosColumnsKey } from './memos.page';

const memo = (id: string, title: string, more: Partial<MemoTableItem> = {}) =>
  memoItem(id, { state: 'open', date: '1891-03-02', untrusted: { title }, ...more });

const page = (results: MemoTableItem[]): MemoTableResult => ({ results, total: results.length, page: 1, pageSize: 50 });

const cells = (root: HTMLElement) =>
  Array.from(root.querySelectorAll('.memos tbody tr')).map((row) => Array.from(row.querySelectorAll('td')).map((td) => td.textContent!.trim()));

describe('MemosPage', () => {
  beforeEach(() => localStorage.removeItem(memosColumnsKey));
  afterEach(() => clearOverlays());

  it('lists memos, filters by state and sorts by date', async () => {
    const { root, answer } = await openListPage<MemoTableResult>('/memos', '/api/memos/list');
    const memos = [memo('n1', 'Who were the parents?'), memo('n2', 'Diary', { state: null, date: null })];
    expect(await answer(page(memos))).toEqual({ pageSize: '50' });

    expect(root.querySelector('h1')?.textContent?.trim()).toBe('Memos');
    expect(root.querySelector('input[aria-label="Search memos by title and text"]')).not.toBeNull();
    expect(Array.from(root.querySelectorAll('.memos tbody a')).map((a) => a.getAttribute('href'))).toEqual(['/memos/n1', '/memos/n2']);
    expect(cells(root)).toEqual([
      ['Who were the parents?', 'Open', formatDate('1891-03-02')],
      ['Diary', '—', '—'],
    ]);
    expect(root.querySelector('.range')?.textContent?.trim()).toBe('1–2 of 2 memos');

    root.querySelector<HTMLButtonElement>('button[aria-label="Filter by state"]')!.click();
    TestBed.tick();
    const options = Array.from(document.body.querySelectorAll<HTMLLabelElement>('ul[aria-label="State"] label'));
    expect(options.map((o) => o.textContent!.trim())).toEqual(['Open', 'Closed', 'No state']);
    document.getElementById(options[0].htmlFor)!.click();
    expect(await answer(page(memos))).toEqual({ state: 'open', pageSize: '50' });
    expect(address()).toEqual({ state: 'open' });

    findButton(root, 'Date')!.click();
    expect(await answer(page(memos))).toEqual({ state: 'open', sort: 'date', pageSize: '50' });
  });

  it('shows a Private badge on a private memo', async () => {
    const { root, answer } = await openListPage<MemoTableResult>('/memos', '/api/memos/list');
    await answer(page([memo('n1', 'Who were the parents?', { isPrivate: true }), memo('n2', 'Diary')]));
    expect(Array.from(root.querySelectorAll('.memos tbody tr')).map((tr) => tr.querySelector('td:first-child [hlmBadge]')?.textContent?.trim() ?? null)).toEqual(['Private', null]);
  });

  it('creates a memo and opens it', async () => {
    const { root, http, answer } = await openListPage<MemoTableResult>('/memos', '/api/memos/list');
    await answer(page([]));

    findButton(root, 'New memo')!.click();
    await dialogDrawn('app-memo-dialog');
    const dialog = document.body.querySelector<HTMLElement>('app-memo-dialog')!;
    expect(dialog.querySelector('h2')!.textContent!.trim()).toBe('New memo');
    const select = dialog.querySelector('select')!;
    expect(select.value).toBe('');
    expect(Array.from(select.options, (o) => o.textContent!.trim())).toEqual(['No state', 'Open', 'Closed']);
    expect(dialog.querySelector('.citations')).toBeNull();

    typeInto('#memo-title', 'Where was Ana married?');
    select.value = 'open';
    select.dispatchEvent(new Event('change'));
    typeInto('#memo-date', '1891');
    typeInto('#memo-text', 'Not in Loay.');
    dialog.querySelector<HTMLButtonElement>('button[type="submit"]')!.click();
    const post = http.expectOne('/api/memos');
    expect(post.request.method).toBe('POST');
    expect(post.request.body).toEqual({ title: 'Where was Ana married?', text: 'Not in Loay.', date: '1891', state: 'open', links: [] });
    post.flush({ id: 'n9' });
    // A write makes the session be read again before the next page is opened.
    await vi.waitFor(() => http.expectOne('/api/auth/me').flush({ userId: 'u1', userName: 'owner', role: 'editor' }));
    await vi.waitFor(() => expect(TestBed.inject(Router).url).toBe('/memos/n9'));
  });

  it('offers a viewer no New memo button', async () => {
    const { root, answer } = await openListPage<MemoTableResult>('/memos', '/api/memos/list', 'viewer');
    await answer(page([memo('n1', 'Diary')]));
    expect(findButton(root, 'New memo')).toBeUndefined();
  });

});
