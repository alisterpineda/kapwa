import { TestBed } from '@angular/core/testing';
import { Router } from '@angular/router';
import { formatDate } from '../core/dates';
import { ResearchNoteTableItem, ResearchNoteTableResult } from '../core/models';
import { clearOverlays, dialogDrawn, findButton, typeInto } from '../testing/dialog';
import { address, openListPage } from '../testing/list-page';
import { researchNoteItem } from '../testing/research-note';
import { researchColumnsKey } from './research.page';

const note = (id: string, title: string, more: Partial<ResearchNoteTableItem> = {}) =>
  researchNoteItem(id, { state: 'open', date: '1891-03-02', untrusted: { title }, ...more });

const page = (results: ResearchNoteTableItem[]): ResearchNoteTableResult => ({ results, total: results.length, page: 1, pageSize: 50 });

const cells = (root: HTMLElement) =>
  Array.from(root.querySelectorAll('.research-notes tbody tr')).map((row) => Array.from(row.querySelectorAll('td')).map((td) => td.textContent!.trim()));

describe('ResearchPage', () => {
  beforeEach(() => localStorage.removeItem(researchColumnsKey));
  afterEach(() => clearOverlays());

  it('lists notes, filters by state and sorts by date', async () => {
    const { root, answer } = await openListPage<ResearchNoteTableResult>('/research', '/api/research-notes/list');
    const notes = [note('n1', 'Who were the parents?'), note('n2', 'Diary', { state: null, date: null })];
    expect(await answer(page(notes))).toEqual({ pageSize: '50' });

    expect(root.querySelector('h1')?.textContent?.trim()).toBe('Research notes');
    expect(root.querySelector('input[aria-label="Search research notes by title and text"]')).not.toBeNull();
    expect(Array.from(root.querySelectorAll('.research-notes tbody a')).map((a) => a.getAttribute('href'))).toEqual(['/research/n1', '/research/n2']);
    expect(cells(root)).toEqual([
      ['Who were the parents?', 'Open', formatDate('1891-03-02')],
      ['Diary', '—', '—'],
    ]);
    expect(root.querySelector('.range')?.textContent?.trim()).toBe('1–2 of 2 research notes');

    root.querySelector<HTMLButtonElement>('button[aria-label="Filter by state"]')!.click();
    TestBed.tick();
    const options = Array.from(document.body.querySelectorAll<HTMLLabelElement>('ul[aria-label="State"] label'));
    expect(options.map((o) => o.textContent!.trim())).toEqual(['Open', 'Closed', 'No state']);
    document.getElementById(options[0].htmlFor)!.click();
    expect(await answer(page(notes))).toEqual({ state: 'open', pageSize: '50' });
    expect(address()).toEqual({ state: 'open' });

    findButton(root, 'Date')!.click();
    expect(await answer(page(notes))).toEqual({ state: 'open', sort: 'date', pageSize: '50' });
  });

  it('shows a Private badge on a private note', async () => {
    const { root, answer } = await openListPage<ResearchNoteTableResult>('/research', '/api/research-notes/list');
    await answer(page([note('n1', 'Who were the parents?', { isPrivate: true }), note('n2', 'Diary')]));
    expect(Array.from(root.querySelectorAll('.research-notes tbody tr')).map((tr) => tr.querySelector('td:first-child [hlmBadge]')?.textContent?.trim() ?? null)).toEqual(['Private', null]);
  });

  it('creates a note and opens it', async () => {
    const { root, http, answer } = await openListPage<ResearchNoteTableResult>('/research', '/api/research-notes/list');
    await answer(page([]));

    findButton(root, 'New research note')!.click();
    await dialogDrawn('app-research-note-dialog');
    const dialog = document.body.querySelector<HTMLElement>('app-research-note-dialog')!;
    expect(dialog.querySelector('h2')!.textContent!.trim()).toBe('New research note');
    const select = dialog.querySelector('select')!;
    expect(select.value).toBe('');
    expect(Array.from(select.options, (o) => o.textContent!.trim())).toEqual(['No state', 'Open', 'Closed']);
    expect(dialog.querySelector('.citations')).toBeNull();

    typeInto('#research-note-title', 'Where was Ana married?');
    select.value = 'open';
    select.dispatchEvent(new Event('change'));
    typeInto('#research-note-date', '1891');
    typeInto('#research-note-text', 'Not in Loay.');
    dialog.querySelector<HTMLButtonElement>('button[type="submit"]')!.click();
    const post = http.expectOne('/api/research-notes');
    expect(post.request.method).toBe('POST');
    expect(post.request.body).toEqual({ title: 'Where was Ana married?', text: 'Not in Loay.', date: '1891', state: 'open', links: [] });
    post.flush({ id: 'n9' });
    // A write makes the session be read again before the next page is opened.
    await vi.waitFor(() => http.expectOne('/api/auth/me').flush({ userId: 'u1', userName: 'owner', role: 'editor' }));
    await vi.waitFor(() => expect(TestBed.inject(Router).url).toBe('/research/n9'));
  });

  it('offers a viewer no New research note button', async () => {
    const { root, answer } = await openListPage<ResearchNoteTableResult>('/research', '/api/research-notes/list', 'viewer');
    await answer(page([note('n1', 'Diary')]));
    expect(findButton(root, 'New research note')).toBeUndefined();
  });

});
