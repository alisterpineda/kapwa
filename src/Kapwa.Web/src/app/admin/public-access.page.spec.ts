import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { expect, vi } from 'vitest';
import { routes } from '../app.routes';
import { SessionService } from '../core/session.service';
import { dialogDrawn, findButton, noContent } from '../testing/dialog';
import { pendingRequest } from '../testing/http';

describe('PublicAccessPage', () => {
  let http: HttpTestingController;
  let harness: RouterTestingHarness;
  let root: HTMLElement;

  async function open(publicAccess: boolean): Promise<void> {
    const navigation = harness.navigateByUrl('/admin/public-access');
    (await pendingRequest(http, '/api/auth/me')).flush({ userId: 'u1', userName: 'owner', role: 'admin' });
    (await pendingRequest(http, '/api/access')).flush({ publicAccess });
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

  it('asks before turning public access on and not before turning it off', async () => {
    await open(false);
    expect(root.textContent).toContain('Public access is off');
    expect(root.textContent).toContain('Only signed-in editors and admins can change the tree.');
    expect(findButton(root, 'Turn off')).toBeUndefined();

    findButton(root, 'Turn on')!.click();
    await dialogDrawn('app-confirm-dialog');
    const dialog = document.body.querySelector('app-confirm-dialog')!;
    expect(dialog.textContent).toContain('Turn on public access?');
    expect(dialog.textContent).toContain(
      "Anyone with this site's address will see every person in the tree, living people included: their names, dates, places and record images. No sign-in is needed.",
    );
    http.expectNone('/api/admin/access');

    findButton(dialog, 'Cancel')!.click();
    TestBed.tick();
    await vi.waitFor(() => expect(document.body.querySelector('app-confirm-dialog')).toBeNull());
    http.expectNone('/api/admin/access');

    findButton(root, 'Turn on')!.click();
    await dialogDrawn('app-confirm-dialog');
    findButton(document.body.querySelector('app-confirm-dialog')!, 'Turn on')!.click();
    const on = await pendingRequest(http, '/api/admin/access');
    expect(on.request.method).toBe('PUT');
    expect(on.request.body).toEqual({ publicAccess: true });
    on.flush(null, noContent);
    harness.detectChanges();
    expect(root.textContent).toContain('Public access is on');
    expect(TestBed.inject(SessionService).publicAccess()).toBe(true);

    findButton(root, 'Turn off')!.click();
    harness.detectChanges();
    expect(document.body.querySelector('app-confirm-dialog')).toBeNull();
    const off = await pendingRequest(http, '/api/admin/access');
    expect(off.request.body).toEqual({ publicAccess: false });
    off.flush(null, noContent);
    harness.detectChanges();
    expect(root.textContent).toContain('Public access is off');
    expect(TestBed.inject(SessionService).publicAccess()).toBe(false);
  });
});
