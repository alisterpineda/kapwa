import { DatePipe } from '@angular/common';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { vi } from 'vitest';
import { routes } from '../app.routes';
import { IssueUpdates } from '../core/issue-updates';
import { IssueListResult, IssueView } from '../core/models';
import { Toasts } from '../core/toasts';
import { clearOverlays, findButton, openRowMenu, typeInto } from '../testing/dialog';
import { issueView, namingPeople } from '../testing/issue';
import { pendingRequest } from '../testing/http';
import { address, openListPage } from '../testing/list-page';

const page = (results: IssueView[]): IssueListResult => ({
  results,
  total: results.length,
  page: 1,
  pageSize: 50,
  checkedAt: '2026-01-01T00:00:00Z',
  mayBeOutOfDate: false,
});

// The category, the problem and the record of each row, between its checkbox and its menu.
const rows = (root: HTMLElement) =>
  Array.from(root.querySelectorAll('.issues tbody tr')).map((row) =>
    Array.from(row.querySelectorAll('td'))
      .slice(1, -1)
      .map((td) => td.textContent!.trim()),
  );

const checkboxes = (root: HTMLElement) => Array.from(root.querySelectorAll<HTMLButtonElement>('.issues tbody hlm-checkbox button'));
const headerBox = (root: HTMLElement) => root.querySelector<HTMLButtonElement>('.issues thead hlm-checkbox button')!;
const bar = (root: HTMLElement) => root.querySelector<HTMLElement>('.selection-bar');
const offered = (root: HTMLElement) => Array.from(bar(root)!.querySelectorAll('button'), (b) => b.textContent!.trim());
const menuOf = (root: HTMLElement, row: number) => openRowMenu(root.querySelectorAll('.issues tbody tr')[row]);

const examples = [
  issueView('a', {
    kind: 'citation_about_living',
    category: 'privacy',
    detail: 'names',
    ...namingPeople(['Ana Reyes'], { type: 'citation', id: 'c1' }, 'Baptisms', 'p4'),
  }),
  issueView('b', {
    kind: 'living_name_in_text',
    category: 'privacy',
    detail: 'title',
    ...namingPeople(['Ana Reyes'], { type: 'source', id: 's1' }, 'Photo of Ana'),
  }),
  issueView('c', {
    factType: 'baptism',
    date: '1890',
    otherDate: '1892',
    untrusted: { record: 'Pedro Reyes', locator: null, people: [], records: [] },
  }),
];

describe('IssuesPage', () => {
  afterEach(() => clearOverlays());

  it('lists issues in words, filters them by category and kind and switches to the dismissed ones', async () => {
    const { root, answer } = await openListPage<IssueListResult>('/issues', '/api/issues');
    expect(await answer(page(examples))).toEqual({ pageSize: '50' });

    expect(root.querySelector('h1')?.textContent?.trim()).toBe('Issues');
    expect(Array.from(root.querySelectorAll('.issues thead th'), (th) => th.textContent!.trim())).toEqual(['', 'Category', 'Problem', 'Record', 'Actions']);
    expect(rows(root)).toEqual([
      ['Privacy', 'Names a living person: Ana Reyes', 'Citation · Baptisms p4'],
      ['Privacy', 'Title names a living person', 'Source · Photo of Ana'],
      ['Data', 'Baptism 1890 is before birth 1892', 'Person · Pedro Reyes'],
    ]);
    expect(Array.from(root.querySelectorAll('.issues tbody a'), (a) => a.getAttribute('href'))).toEqual([
      '/citations/c1',
      '/sources/s1',
      '/persons/p1',
    ]);
    expect(root.querySelector('.range')?.textContent?.trim()).toBe('1–3 of 3 issues');

    root.querySelector<HTMLButtonElement>('button[aria-label="Filter by kind"]')!.click();
    TestBed.tick();
    const options = Array.from(document.body.querySelectorAll<HTMLLabelElement>('ul[aria-label="Kind"] label'));
    expect(options.map((o) => o.textContent!.trim())).toEqual([
      'Citation about a living person',
      'Memo about a living person',
      'Original of a living person’s photo',
      'Living person named in text',
      'Dated before birth',
      'Dated after death',
      'Parent not older than child',
      'Born after a parent’s death',
      'Relationship recorded twice',
      'Parent-child loop',
      'Citation loaded twice',
      'Couple recorded twice',
      'External ID shared by several people',
      'Possible duplicate people',
    ]);
    document.getElementById(options[0].htmlFor)!.click();
    expect(await answer(page(examples))).toEqual({ kind: 'citation_about_living', pageSize: '50' });
    expect(address()).toEqual({ kind: 'citation_about_living' });

    findButton(root, 'Dismissed')!.click();
    expect(await answer(page(examples))).toEqual({
      kind: 'citation_about_living',
      state: 'dismissed',
      pageSize: '50',
    });
    expect(address()).toEqual({ kind: 'citation_about_living', state: 'dismissed' });

    root.querySelector<HTMLButtonElement>('button[aria-label="Filter by category"]')!.click();
    TestBed.tick();
    const categories = Array.from(document.body.querySelectorAll<HTMLLabelElement>('ul[aria-label="Category"] label'));
    expect(categories.map((o) => o.textContent!.trim())).toEqual(['Privacy', 'Data']);
    document.getElementById(categories[0].htmlFor)!.click();
    const both = { category: 'privacy', kind: 'citation_about_living', state: 'dismissed' };
    expect(await answer(page(examples))).toEqual({ ...both, pageSize: '50' });
    expect(address()).toEqual(both);

    // Clearing the filters stays on the dismissed list.
    findButton(root, 'Reset')!.click();
    expect(await answer(page(examples))).toEqual({ state: 'dismissed', pageSize: '50' });

    findButton(root, 'Open')!.click();
    expect(await answer(page(examples))).toEqual({ pageSize: '50' });
    expect(address()).toEqual({});
  });

  it('says there are no issues, and apart from that no dismissed ones or no matches', async () => {
    const { root, answer } = await openListPage<IssueListResult>('/issues', '/api/issues');
    await answer(page([]));
    expect(root.textContent).toContain('No issues.');

    findButton(root, 'Dismissed')!.click();
    await answer(page([]));
    expect(root.textContent).toContain('No dismissed issues.');
    expect(root.textContent).not.toContain('No issues.');

    typeInto('#issues-search', 'ana');
    expect(await answer(page([]))).toEqual({ q: 'ana', state: 'dismissed', pageSize: '50' });
    expect(root.textContent).toContain('No issues match');
    expect(root.textContent).not.toContain('No dismissed issues.');
  });

  it('dismisses and makes private the ticked issues', async () => {
    const { root, answer, http, harness } = await openListPage<IssueListResult>('/issues', '/api/issues');
    const done = vi.spyOn(TestBed.inject(Toasts), 'success').mockImplementation(() => undefined);
    const citation = issueView('a', { ...examples[0], canMakePrivate: true });
    const person = examples[2];
    const list = page([citation, person]);
    await answer(list);
    expect(bar(root)).toBeNull();
    expect(checkboxes(root).map((box) => box.getAttribute('aria-label'))).toEqual([
      'Names a living person: Ana Reyes, Citation · Baptisms p4',
      'Baptism 1890 is before birth 1892, Person · Pedro Reyes',
    ]);

    checkboxes(root)[0].click();
    harness.detectChanges();
    expect(headerBox(root).getAttribute('aria-checked')).toBe('mixed');
    checkboxes(root)[1].click();
    harness.detectChanges();
    expect(headerBox(root).getAttribute('aria-checked')).toBe('true');
    expect(bar(root)!.textContent).toContain('2 selected');
    expect(offered(root)).toEqual(['Make private', 'Dismiss']);
    expect(findButton(bar(root)!, 'Make private')!.disabled).toBe(true);

    findButton(bar(root)!, 'Dismiss')!.click();
    harness.detectChanges();
    expect(findButton(bar(root)!, 'Dismiss')!.disabled).toBe(true);
    const dismiss = await pendingRequest(http, '/api/issues/dismiss');
    expect(dismiss.request.method).toBe('POST');
    expect(dismiss.request.body).toEqual({
      issues: [
        { key: 'a', fingerprint: 'a-values' },
        { key: 'c', fingerprint: 'c-values' },
      ],
    });
    dismiss.flush({ count: 2 });
    await answer(list);
    expect(done).toHaveBeenLastCalledWith('2 issues dismissed');
    expect(bar(root)).toBeNull();
    expect(checkboxes(root).map((box) => box.getAttribute('aria-checked'))).toEqual(['false', 'false']);

    checkboxes(root)[0].click();
    harness.detectChanges();
    expect(findButton(bar(root)!, 'Make private')!.disabled).toBe(false);
    findButton(bar(root)!, 'Make private')!.click();
    const makePrivate = await pendingRequest(http, '/api/issues/make-private');
    expect(makePrivate.request.body).toEqual({ keys: ['a'] });
    makePrivate.flush({ count: 1 });
    await answer(page([person]));
    expect(done).toHaveBeenLastCalledWith('Made private');
  });

  it('ticks and clears every row from the header, and keeps the ticks when an action is refused', async () => {
    const { root, answer, http, harness } = await openListPage<IssueListResult>('/issues', '/api/issues');
    const refused = vi.spyOn(TestBed.inject(Toasts), 'error').mockImplementation(() => undefined);
    const done = vi.spyOn(TestBed.inject(Toasts), 'success').mockImplementation(() => undefined);
    const list = page([issueView('a', { ...examples[0], canMakePrivate: true }), issueView('b', { ...examples[1], canMakePrivate: true })]);
    await answer(list);

    headerBox(root).click();
    harness.detectChanges();
    expect(bar(root)!.textContent).toContain('2 selected');
    headerBox(root).click();
    harness.detectChanges();
    expect(bar(root)).toBeNull();

    headerBox(root).click();
    harness.detectChanges();
    findButton(bar(root)!, 'Make private')!.click();
    (await pendingRequest(http, '/api/issues/make-private')).flush(
      { code: 'invalid_value', message: 'This record cannot be private.' },
      { status: 400, statusText: 'Bad Request' },
    );
    harness.detectChanges();
    expect(refused).toHaveBeenCalledExactlyOnceWith('Could not make private', 'This record cannot be private.');
    expect(bar(root)!.textContent).toContain('2 selected');
    expect(findButton(bar(root)!, 'Make private')!.disabled).toBe(false);
    http.expectNone((r) => r.url === '/api/issues');

    findButton(bar(root)!, 'Make private')!.click();
    (await pendingRequest(http, '/api/issues/make-private')).flush({ count: 2 });
    await answer(page([]));
    expect(done).toHaveBeenLastCalledWith('Made private: records of 2 issues');
  });

  it('says how many issues were acted on when some were no longer issues', async () => {
    const { root, answer, http, harness } = await openListPage<IssueListResult>('/issues', '/api/issues');
    const refused = vi.spyOn(TestBed.inject(Toasts), 'error').mockImplementation(() => undefined);
    const done = vi.spyOn(TestBed.inject(Toasts), 'success').mockImplementation(() => undefined);
    const list = page([issueView('a', { ...examples[0], canMakePrivate: true }), issueView('b', { ...examples[1], canMakePrivate: true })]);
    await answer(list);

    const act = async (rowCount: number, button: string, url: string, count: number) => {
      checkboxes(root)
        .slice(0, rowCount)
        .forEach((box) => box.click());
      harness.detectChanges();
      findButton(bar(root)!, button)!.click();
      (await pendingRequest(http, url)).flush({ count });
      await answer(list);
    };

    await act(2, 'Make private', '/api/issues/make-private', 1);
    expect(done).toHaveBeenLastCalledWith('Made private: records of 1 of 2 issues');
    await act(2, 'Dismiss', '/api/issues/dismiss', 1);
    expect(done).toHaveBeenLastCalledWith('1 of 2 issues dismissed');
    expect(refused).not.toHaveBeenCalled();

    await act(1, 'Make private', '/api/issues/make-private', 0);
    expect(refused).toHaveBeenLastCalledWith('Could not make private', 'It is no longer an issue.');
    await act(2, 'Dismiss', '/api/issues/dismiss', 0);
    expect(refused).toHaveBeenLastCalledWith('Could not dismiss', 'They are no longer issues.');
    expect(done).toHaveBeenCalledTimes(2);
  });

  it('reads the list again when an issue changed before it was dismissed', async () => {
    const { root, answer, http, harness } = await openListPage<IssueListResult>('/issues', '/api/issues');
    const refused = vi.spyOn(TestBed.inject(Toasts), 'error').mockImplementation(() => undefined);
    await answer(page([examples[0]]));

    checkboxes(root)[0].click();
    harness.detectChanges();
    findButton(bar(root)!, 'Dismiss')!.click();
    (await pendingRequest(http, '/api/issues/dismiss')).flush(
      { code: 'issue_changed', message: 'An issue changed.' },
      { status: 400, statusText: 'Bad Request' },
    );
    await answer(page([{ ...examples[0], fingerprint: 'new', ...namingPeople(['Ana Reyes', 'Ben Cruz'], examples[0].record, 'Baptisms', 'p4') }]));

    expect(refused).toHaveBeenCalledExactlyOnceWith('Could not dismiss', 'An issue changed.');
    expect(rows(root)).toEqual([['Privacy', 'Names living people: Ana Reyes and Ben Cruz', 'Citation · Baptisms p4']]);
    expect(bar(root)).toBeNull();
  });

  it('reads the list again when it changed and keeps the ticks of issues still there', async () => {
    const { root, answer, harness } = await openListPage<IssueListResult>('/issues', '/api/issues');
    await answer(page([examples[0], examples[2]]));
    checkboxes(root).forEach((box) => box.click());
    harness.detectChanges();
    expect(bar(root)!.textContent).toContain('2 selected');

    TestBed.inject(IssueUpdates).bump();
    await answer(page([examples[2], issueView('d', examples[1])]));

    expect(checkboxes(root).map((box) => box.getAttribute('aria-checked'))).toEqual(['true', 'false']);
    expect(bar(root)!.textContent).toContain('1 selected');
  });

  it('drops the tick of an issue whose values changed, so that only what was read is dismissed', async () => {
    const { root, answer, harness } = await openListPage<IssueListResult>('/issues', '/api/issues');
    await answer(page([examples[0], examples[2]]));
    checkboxes(root).forEach((box) => box.click());
    harness.detectChanges();

    TestBed.inject(IssueUpdates).bump();
    await answer(page([{ ...examples[0], date: '1789', fingerprint: 'changed' }, examples[2]]));

    expect(checkboxes(root).map((box) => box.getAttribute('aria-checked'))).toEqual(['false', 'true']);
    expect(bar(root)!.textContent).toContain('1 selected');
  });

  it('says when the tree was last checked', async () => {
    const { root, answer, http } = await openListPage<IssueListResult>('/issues', '/api/issues');
    const checked = `Last checked ${new DatePipe('en-US').transform('2026-01-01T00:00:00Z', 'medium')}`;
    await answer(page([]));
    expect(root.querySelector('header p')?.textContent?.trim()).toBe(checked);

    vi.useFakeTimers({ toFake: ['setTimeout', 'clearTimeout'] });
    try {
      TestBed.inject(IssueUpdates).bump();
      await answer({ ...page([]), checkedAt: null });
      expect(root.querySelector('header p')?.textContent?.trim()).toBe('Not checked yet.');
      http.expectNone((r) => r.url === '/api/issues');

      await vi.advanceTimersByTimeAsync(5000);
      await answer(page([]));
      expect(root.querySelector('header p')?.textContent?.trim()).toBe(checked);

      await vi.advanceTimersByTimeAsync(60000);
      http.expectNone((r) => r.url === '/api/issues');
    } finally {
      vi.useRealTimers();
    }
  });

  it('offers Make private only where the record takes it, and Restore on a dismissed issue', async () => {
    const { root, answer, http, harness } = await openListPage<IssueListResult>('/issues', '/api/issues');
    const done = vi.spyOn(TestBed.inject(Toasts), 'success').mockImplementation(() => undefined);
    const list = page([issueView('a', { ...examples[0], canMakePrivate: true }), examples[2]]);
    await answer(list);

    expect(menuOf(root, 1).map((item) => item.textContent!.trim())).toEqual(['Dismiss']);
    const items = menuOf(root, 0);
    expect(items.map((item) => item.textContent!.trim())).toEqual(['Make private', 'Dismiss']);
    items[1].click();
    const dismiss = await pendingRequest(http, '/api/issues/dismiss');
    expect(dismiss.request.body).toEqual({ issues: [{ key: 'a', fingerprint: 'a-values' }] });
    dismiss.flush({ count: 1 });
    await answer(list);
    expect(done).toHaveBeenLastCalledWith('1 issue dismissed');

    findButton(root, 'Dismissed')!.click();
    await answer(list);
    checkboxes(root)[0].click();
    harness.detectChanges();
    expect(offered(root)).toEqual(['Restore']);
    const dismissed = menuOf(root, 0);
    expect(dismissed.map((item) => item.textContent!.trim())).toEqual(['Restore']);
    dismissed[0].click();
    const restore = await pendingRequest(http, '/api/issues/restore');
    expect(restore.request.body).toEqual({ keys: ['a'] });
    restore.flush({ count: 1 });
    await answer(page([]));
    expect(done).toHaveBeenLastCalledWith('1 issue restored');
  });

  it('shows a viewer the issues with nothing to act on them', async () => {
    const { root, answer } = await openListPage<IssueListResult>('/issues', '/api/issues', 'viewer');
    await answer(page(examples));

    expect(Array.from(root.querySelectorAll('.issues thead th'), (th) => th.textContent!.trim())).toEqual(['Category', 'Problem', 'Record']);
    const drawn = Array.from(root.querySelectorAll('.issues tbody tr'));
    expect(drawn.map((row) => row.querySelectorAll('td').length)).toEqual([3, 3, 3]);
    expect(drawn.map((row) => row.querySelector('a')?.getAttribute('href'))).toEqual(['/citations/c1', '/sources/s1', '/persons/p1']);
    expect(root.querySelector('hlm-checkbox')).toBeNull();
    expect(bar(root)).toBeNull();
    expect(root.querySelector('app-row-menu')).toBeNull();

    findButton(root, 'Dismissed')!.click();
    expect(await answer(page(examples))).toEqual({ state: 'dismissed', pageSize: '50' });
    expect(root.querySelector('app-row-menu')).toBeNull();
  });

  it('sends a guest to the start page', async () => {
    await TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter(routes)],
    }).compileComponents();
    const http = TestBed.inject(HttpTestingController);
    const harness = await RouterTestingHarness.create();
    const navigation = harness.navigateByUrl('/issues');
    const guest = { userId: 'u2', userName: 'vi', role: 'guest' };
    (await pendingRequest(http, '/api/auth/me')).flush(guest);
    await navigation;

    expect(TestBed.inject(Router).url).toBe('/');
    http.expectNone((r) => r.url === '/api/issues');
  });
});
