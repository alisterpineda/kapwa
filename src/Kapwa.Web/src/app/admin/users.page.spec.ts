import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Router, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { expect, vi } from 'vitest';
import { routes } from '../app.routes';
import { SessionService } from '../core/session.service';
import { Toasts } from '../core/toasts';
import { noContent } from '../testing/dialog';
import { pendingRequest } from '../testing/http';

describe('UsersPage', () => {
  let http: HttpTestingController;
  let harness: RouterTestingHarness;
  let root: HTMLElement;

  const users = [
    { id: 'u1', userName: 'owner', role: 'admin', createdAt: '2026-12-01T10:00:00Z' },
    { id: 'u2', userName: 'maria', role: 'editor', createdAt: '2026-12-02T10:00:00Z' },
  ];

  async function open(rolesFromGroups: boolean): Promise<void> {
    const navigation = harness.navigateByUrl('/admin/users');
    (await pendingRequest(http, '/api/auth/me')).flush({ userId: 'u1', userName: 'owner', role: 'admin' });
    (await pendingRequest(http, '/api/admin/users')).flush({ rolesFromGroups, users });
    await navigation;
    harness.detectChanges();
    root = harness.routeNativeElement as HTMLElement;
  }

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter(routes)],
    }).compileComponents();
    http = TestBed.inject(HttpTestingController);
    harness = await RouterTestingHarness.create();
  });

  it('changes a role and says in a toast why a change was refused', async () => {
    const shown = vi.spyOn(TestBed.inject(Toasts), 'error').mockImplementation(() => undefined);
    await open(false);
    const rows = Array.from(root.querySelectorAll('tbody tr'));
    expect(rows.length).toBe(2);
    expect(rows[0].textContent).toContain('owner');
    expect(rows[1].textContent).toContain('maria');

    const select = rows[1].querySelector('select')!;
    expect(select.value).toBe('editor');
    select.value = 'viewer';
    select.dispatchEvent(new Event('change'));
    const request = await pendingRequest(http, '/api/admin/users/u2/role');
    expect(request.request.method).toBe('PUT');
    expect(request.request.body).toEqual({ role: 'viewer' });
    request.flush(null, noContent);
    harness.detectChanges();
    expect(root.querySelector('[role="alert"]')).toBeNull();

    const first = root.querySelectorAll('tbody tr')[0].querySelector('select')!;
    first.value = 'viewer';
    first.dispatchEvent(new Event('change'));
    harness.detectChanges();
    (await pendingRequest(http, '/api/admin/users/u1/role')).flush(
      { code: 'last_admin', message: 'Kapwa needs at least one admin.' },
      { status: 400, statusText: 'Bad Request' },
    );
    harness.detectChanges();
    harness.detectChanges();
    expect(shown).toHaveBeenCalledExactlyOnceWith("Could not change owner's role", 'Kapwa needs at least one admin.');
    expect(root.querySelectorAll('tbody tr')[0].querySelector('select')!.value).toBe('admin');
  });

  it('keeps the role the server holds when an earlier change is refused after a later one was saved', async () => {
    await open(false);
    const select = root.querySelectorAll('tbody tr')[1].querySelector('select')!;
    select.value = 'viewer';
    select.dispatchEvent(new Event('change'));
    const first = await pendingRequest(http, '/api/admin/users/u2/role');
    select.value = 'none';
    select.dispatchEvent(new Event('change'));
    const requests = http.match('/api/admin/users/u2/role');
    expect(requests.length).toBe(1);
    requests[0].flush(null, noContent);
    harness.detectChanges();
    first.flush({ code: 'conflict', message: 'Could not save.' }, { status: 400, statusText: 'Bad Request' });
    harness.detectChanges();
    harness.detectChanges();
    expect(root.querySelectorAll('tbody tr')[1].querySelector('select')!.value).toBe('none');
  });

  it('sends an admin who gives up their own admin role home with the new role', async () => {
    await open(false);
    const own = root.querySelectorAll('tbody tr')[0].querySelector('select')!;
    own.value = 'editor';
    own.dispatchEvent(new Event('change'));
    (await pendingRequest(http, '/api/admin/users/u1/role')).flush(null, noContent);
    (await pendingRequest(http, '/api/auth/me')).flush({ userId: 'u1', userName: 'owner', role: 'editor' });
    await vi.waitFor(() => expect(TestBed.inject(Router).url).toBe('/'));
    expect(TestBed.inject(SessionService).isAdmin()).toBe(false);
  });

  it('shows the roles as text with a note when they come from groups', async () => {
    await open(true);
    expect(root.querySelector('select')).toBeNull();
    expect(root.textContent).toContain('Roles come from the identity provider');
    expect(root.querySelectorAll('tbody tr')[1].textContent).toContain('Editor');
  });
});
