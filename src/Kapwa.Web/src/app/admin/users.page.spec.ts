import '../testing/layout';
import { TestBed } from '@angular/core/testing';
import { Router } from '@angular/router';
import { expect, vi } from 'vitest';
import { TreePersonView, UserTableItem, UserTableResult } from '../core/models';
import { SessionService } from '../core/session.service';
import { Toasts } from '../core/toasts';
import { clearOverlays, findButton, noContent } from '../testing/dialog';
import { pendingRequest } from '../testing/http';
import { address, openListPage } from '../testing/list-page';
import { personHit } from '../testing/person-picker';
import { personInSlot, personSlots } from '../testing/person-slot';
import { usersColumnsKey } from './users.page';

const owner: UserTableItem = { id: 'u1', userName: 'owner', role: 'admin', createdAt: '2026-12-01T10:00:00Z', person: null };
const maria: UserTableItem = { id: 'u2', userName: 'maria', role: 'editor', createdAt: '2026-12-02T10:00:00Z', person: null };

const ana: TreePersonView = { personId: 'p1', sex: 'female', untrusted: { nameAsWritten: 'Ana Cruz' }, life: null };
const ben: TreePersonView = { personId: 'p2', sex: 'male', untrusted: { nameAsWritten: 'Ben Cruz' }, life: null };

const page = (results: UserTableItem[], more: Partial<UserTableResult> = {}): UserTableResult => ({
  results,
  total: results.length,
  page: 1,
  pageSize: 50,
  rolesFromGroups: false,
  facets: { role: { admin: 1, editor: 1, viewer: 0, guest: 0, none: 0 } },
  ...more,
});

const headers = (root: HTMLElement) => Array.from(root.querySelectorAll('.users th')).map((th) => th.textContent!.trim());
const rows = (root: HTMLElement) => Array.from(root.querySelectorAll('tbody tr'));
const slotIn = (row: Element) => row.querySelector<HTMLElement>('app-person-slot')!;
const openUsersPage = (url = '/admin/users') => openListPage<UserTableResult>(url, '/api/admin/users', 'admin');

function pick(select: HTMLSelectElement, value: string): void {
  select.value = value;
  select.dispatchEvent(new Event('change'));
}

describe('UsersPage', () => {
  beforeEach(() => localStorage.removeItem(usersColumnsKey));
  afterEach(() => clearOverlays());

  it('lists the newest users first with their roles and when each was created', async () => {
    const { root, answer } = await openUsersPage();
    expect(await answer(page([maria, owner]))).toEqual({ pageSize: '50' });
    expect(headers(root)).toEqual(['Name', 'Role', 'Person', 'Created']);
    expect(rows(root).map((r) => r.querySelector('td')!.textContent!.trim())).toEqual(['maria', 'owner']);
    expect(root.querySelector('.range')?.textContent?.trim()).toBe('1–2 of 2 users');
  });

  it('sends the search, role and sort the address names, and Reset clears the search and roles', async () => {
    const { root, answer } = await openUsersPage('/admin/users?q=mar&role=editor,none&sort=name');
    expect(await answer(page([maria]))).toEqual({ q: 'mar', role: 'editor,none', sort: 'name', pageSize: '50' });
    expect(root.querySelector('[aria-label="Role: Editor, No access"]')).not.toBeNull();

    findButton(root, 'Reset')!.click();
    expect(await answer(page([maria, owner]))).toEqual({ sort: 'name', pageSize: '50' });
    expect(address()).toEqual({ sort: 'name' });

    findButton(root.querySelector('thead')!, 'Role')!.click();
    expect(await answer(page([owner, maria]))).toEqual({ sort: 'role', pageSize: '50' });
  });

  it('offers every role, most access first', async () => {
    const { root, answer, http } = await openUsersPage();
    await answer(page([owner, maria]));

    const select = rows(root)[1].querySelector('select')!;
    expect(Array.from(select.options).map((o) => o.textContent!.trim())).toEqual(['Admin', 'Editor', 'Viewer', 'Guest', 'No access']);
    pick(select, 'guest');
    const request = await pendingRequest(http, '/api/admin/users/u2/role');
    expect(request.request.body).toEqual({ role: 'guest' });
    request.flush(null, noContent);
    await answer(page([owner, { ...maria, role: 'guest' }]));
  });

  it('changes a role, reads the list again, and says in a toast why a change was refused', async () => {
    const { root, answer, http, harness } = await openUsersPage();
    const shown = vi.spyOn(TestBed.inject(Toasts), 'error').mockImplementation(() => undefined);
    await answer(page([owner, maria]));

    const select = rows(root)[1].querySelector('select')!;
    expect(select.value).toBe('editor');
    pick(select, 'viewer');
    const request = await pendingRequest(http, '/api/admin/users/u2/role');
    expect(request.request.method).toBe('PUT');
    expect(request.request.body).toEqual({ role: 'viewer' });
    request.flush(null, noContent);
    await answer(page([owner, { ...maria, role: 'viewer' }], { facets: { role: { admin: 1, editor: 0, viewer: 1, guest: 0, none: 0 } } }));
    expect(rows(root)[1].querySelector('select')!.value).toBe('viewer');

    pick(rows(root)[0].querySelector('select')!, 'viewer');
    harness.detectChanges();
    (await pendingRequest(http, '/api/admin/users/u1/role')).flush(
      { code: 'last_admin', message: 'Kapwa needs at least one admin.' },
      { status: 400, statusText: 'Bad Request' },
    );
    harness.detectChanges();
    harness.detectChanges();
    expect(shown).toHaveBeenCalledExactlyOnceWith("Could not change owner's role", 'Kapwa needs at least one admin.');
    expect(rows(root)[0].querySelector('select')!.value).toBe('admin');
  });

  it('moves to the last page that has rows when a saved user leaves the last page', async () => {
    const { root, answer, http } = await openUsersPage('/admin/users?role=editor&page=2');
    expect(await answer(page([maria], { total: 51, page: 2 }))).toEqual({ role: 'editor', page: '2', pageSize: '50' });
    pick(rows(root)[0].querySelector('select')!, 'viewer');
    (await pendingRequest(http, '/api/admin/users/u2/role')).flush(null, noContent);
    expect(await answer(page([], { total: 50, page: 2 }))).toEqual({ role: 'editor', page: '2', pageSize: '50' });
    expect(await answer(page([owner], { total: 50, page: 1 }))).toEqual({ role: 'editor', pageSize: '50' });
    expect(address()).toEqual({ role: 'editor' });
    expect(rows(root).length).toBe(1);
  });

  it('keeps the role the server holds when an earlier change is refused after a later one was saved', async () => {
    const { root, answer, http, harness } = await openUsersPage();
    await answer(page([owner, maria]));
    const select = rows(root)[1].querySelector('select')!;
    pick(select, 'viewer');
    const first = await pendingRequest(http, '/api/admin/users/u2/role');
    pick(select, 'none');
    const requests = http.match('/api/admin/users/u2/role');
    expect(requests.length).toBe(1);
    requests[0].flush(null, noContent);
    harness.detectChanges();
    first.flush({ code: 'conflict', message: 'Could not save.' }, { status: 400, statusText: 'Bad Request' });
    harness.detectChanges();
    harness.detectChanges();
    expect(rows(root)[1].querySelector('select')!.value).toBe('none');
  });

  it('sends an admin who gives up their own admin role home with the new role', async () => {
    const { root, answer, http } = await openUsersPage();
    await answer(page([owner, maria]));
    pick(rows(root)[0].querySelector('select')!, 'editor');
    (await pendingRequest(http, '/api/admin/users/u1/role')).flush(null, noContent);
    (await pendingRequest(http, '/api/auth/me')).flush({ userId: 'u1', userName: 'owner', role: 'editor' });
    await vi.waitFor(() => expect(TestBed.inject(Router).url).toBe('/'));
    expect(TestBed.inject(SessionService).isAdmin()).toBe(false);
  });

  it('shows the roles as text with a note when they come from groups', async () => {
    const { root, answer } = await openUsersPage();
    await answer(page([owner, maria], { rolesFromGroups: true }));
    expect(root.querySelector('select')).toBeNull();
    expect(root.textContent).toContain('Roles come from the identity provider');
    expect(rows(root)[1].textContent).toContain('Editor');
    expect(rows(root).map((row) => personInSlot(slotIn(row)))).toEqual([null, null]);
  });

  it('sets, changes and clears who a user is', async () => {
    const { root, answer, http, harness } = await openUsersPage();
    const session = TestBed.inject(SessionService);
    const { open, search, pick: choose } = personSlots(http, async () => {
      await harness.fixture.whenStable();
      harness.detectChanges();
    });
    await answer(page([owner, { ...maria, person: ana }]));
    const people = () => rows(root).map((row) => personInSlot(slotIn(row)));
    expect(people()).toEqual([null, 'Ana Cruz']);
    expect(slotIn(rows(root)[1]).querySelector('button')!.getAttribute('aria-label')).toBe('Person of maria: Ana Cruz');

    /** Answers the change of the user's person and gives what it sent. */
    const saved = async (userId: string): Promise<unknown> => {
      const request = await pendingRequest(http, `/api/admin/users/${userId}/person`);
      expect(request.request.method).toBe('PUT');
      request.flush(null, noContent);
      return request.request.body;
    };

    await open(slotIn(rows(root)[1]));
    await search('Ben', [personHit('p2', 'Ben Cruz')]);
    await choose('Ben Cruz');
    expect(await saved('u2')).toEqual({ personId: 'p2' });
    harness.detectChanges();
    expect(people()).toEqual([null, 'Ben Cruz']);
    await answer(page([owner, { ...maria, person: ben }]));
    expect(people()).toEqual([null, 'Ben Cruz']);
    expect(session.user()!.personId).toBeUndefined();

    await open(slotIn(rows(root)[1]));
    await choose('Clear');
    expect(await saved('u2')).toEqual({ personId: null });
    await answer(page([owner, maria]));
    expect(people()).toEqual([null, null]);

    await open(slotIn(rows(root)[0]));
    await search('Ana', [personHit('p1', 'Ana Cruz')]);
    await choose('Ana Cruz');
    expect(await saved('u1')).toEqual({ personId: 'p1' });
    await answer(page([{ ...owner, person: ana }, maria]));
    expect(people()).toEqual(['Ana Cruz', null]);
    expect(session.user()!.personId).toBe('p1');
  });

  it('keeps the person and says why when a change is refused', async () => {
    const { root, answer, http, harness } = await openUsersPage();
    const shown = vi.spyOn(TestBed.inject(Toasts), 'error').mockImplementation(() => undefined);
    const { open, search, pick: choose } = personSlots(http, async () => {
      await harness.fixture.whenStable();
      harness.detectChanges();
    });
    await answer(page([owner, { ...maria, person: ana }]));
    await open(slotIn(rows(root)[1]));
    await search('Ben', [personHit('p2', 'Ben Cruz')]);
    await choose('Ben Cruz');
    (await pendingRequest(http, '/api/admin/users/u2/person')).flush(
      { code: 'record_not_found', message: 'The person does not exist.' },
      { status: 404, statusText: 'Not Found' },
    );
    harness.detectChanges();
    expect(shown).toHaveBeenCalledExactlyOnceWith("Could not change maria's person", 'The person does not exist.');
    expect(personInSlot(slotIn(rows(root)[1]))).toBe('Ana Cruz');
  });

  it('says so when the list cannot be loaded', async () => {
    const { root, answer } = await openUsersPage();
    await answer(null);
    expect(root.querySelector('[role="alert"]')?.textContent).toContain('Could not load the users');
  });
});
