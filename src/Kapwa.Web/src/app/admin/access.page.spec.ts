import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Router, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { expect, vi } from 'vitest';
import { routes } from '../app.routes';
import { copiesPersist } from './access-summary';
import { AudienceSettingsView } from '../core/models';
import { SessionService } from '../core/session.service';
import { confirmDialog, dialogDrawn, findButton, hostConfirmations, noContent } from '../testing/dialog';
import { openRequest, pendingRequest } from '../testing/http';

const visitorsDefault: AudienceSettingsView = {
  level: 'masked',
  givenName: 'hidden',
  surname: 'full',
  facts: false,
  relationships: true,
  photo: false,
  notes: false,
  externalIds: false,
  citationsInFull: false,
  sourceFiles: false,
};
const viewersDefault: AudienceSettingsView = { ...visitorsDefault, level: 'visible', sourceFiles: true };

describe('AccessPage', () => {
  let http: HttpTestingController;
  let harness: RouterTestingHarness;
  let root: HTMLElement;

  async function open(
    publicAccess: boolean,
    visitors: AudienceSettingsView = { ...visitorsDefault, level: 'visible' },
    viewers: AudienceSettingsView = viewersDefault,
    url = '/admin/access',
    recentDeathYears: number | null = null,
  ): Promise<void> {
    const navigation = harness.navigateByUrl(url);
    (await pendingRequest(http, '/api/auth/me')).flush({ userId: 'u1', userName: 'owner', role: 'admin' });
    (await pendingRequest(http, '/api/admin/access')).flush({
      publicAccess,
      visitors,
      viewers,
      recentDeathYears,
      defaults: { visitors: visitorsDefault, viewers: viewersDefault },
    });
    await navigation;
    harness.detectChanges();
    root = harness.routeNativeElement as HTMLElement;
  }

  function publicSwitch(): HTMLButtonElement {
    return root.querySelector<HTMLButtonElement>('#public-access-switch')!;
  }

  function clickPreset(label: string): void {
    const btn = Array.from(root.querySelectorAll<HTMLButtonElement>('button[aria-pressed]')).find((b) =>
      b.textContent?.includes(label),
    )!;
    btn.click();
  }

  const recentDeaths = 'Enter a whole number from 1 to 110, or leave it empty.';

  function recentDeathField(): HTMLInputElement {
    return root.querySelector<HTMLInputElement>('#recent-death-years')!;
  }

  function typeRecentDeaths(text: string): void {
    const input = recentDeathField();
    input.value = text;
    input.dispatchEvent(new Event('input'));
    harness.detectChanges();
  }

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter(routes)],
    }).compileComponents();
    hostConfirmations();
    http = TestBed.inject(HttpTestingController);
    harness = await RouterTestingHarness.create();
  });

  it('asks before turning public access on and not before turning it off', async () => {
    await open(false);
    expect(root.textContent).toContain('Only signed-in editors and admins can change the tree.');
    expect(publicSwitch().getAttribute('aria-checked')).toBe('false');

    publicSwitch().click();
    await dialogDrawn(confirmDialog);
    const dialog = document.body.querySelector(confirmDialog)!;
    expect(dialog.textContent).toContain('Turn on public access?');
    expect(dialog.textContent).toContain(
      "Anyone with this site's address will see every person in the tree, living people included: their names, dates, places and record images. No sign-in is needed.",
    );
    http.expectNone('/api/admin/access');

    findButton(dialog, 'Cancel')!.click();
    TestBed.tick();
    await vi.waitFor(() => expect(document.body.querySelector(confirmDialog)).toBeNull());
    http.expectNone('/api/admin/access');
    harness.detectChanges();
    expect(publicSwitch().getAttribute('aria-checked')).toBe('false');

    publicSwitch().click();
    await dialogDrawn(confirmDialog);
    findButton(document.body.querySelector(confirmDialog)!, 'Turn on')!.click();
    const on = await pendingRequest(http, '/api/admin/access');
    expect(on.request.method).toBe('PUT');
    expect(on.request.body).toEqual({ publicAccess: true });
    on.flush(null, noContent);
    harness.detectChanges();
    expect(publicSwitch().getAttribute('aria-checked')).toBe('true');
    expect(TestBed.inject(SessionService).publicAccess()).toBe(true);

    publicSwitch().click();
    harness.detectChanges();
    expect(document.body.querySelector(confirmDialog)).toBeNull();
    const off = await pendingRequest(http, '/api/admin/access');
    expect(off.request.body).toEqual({ publicAccess: false });
    off.flush(null, noContent);
    harness.detectChanges();
    expect(publicSwitch().getAttribute('aria-checked')).toBe('false');
    expect(TestBed.inject(SessionService).publicAccess()).toBe(false);
  });

  it('describes the saved visitor level when asking to turn public access on', async () => {
    const confirmText = async (): Promise<string> => {
      publicSwitch().click();
      await dialogDrawn(confirmDialog);
      const dialog = document.body.querySelector(confirmDialog)!;
      const text = dialog.textContent ?? '';
      findButton(dialog, 'Cancel')!.click();
      TestBed.tick();
      await vi.waitFor(() => expect(document.body.querySelector(confirmDialog)).toBeNull());
      return text;
    };

    await open(false, visitorsDefault);
    let text = await confirmText();
    expect(text).toContain("Living people will show as 'Living' and their surname, with their relationships and nothing else.");
    expect(text).toContain('No source files will show.');
    expect(text).not.toContain('living people included');

    // An edit not yet saved does not change what the dialog describes.
    root.querySelector<HTMLElement>('#visitors-level-hidden')!.click();
    harness.detectChanges();
    expect(await confirmText()).toContain("Living people will show as 'Living' and their surname");

    // Once saved, it does.
    findButton(root, 'Save')!.click();
    (await pendingRequest(http, '/api/admin/access/living')).flush(null, noContent);
    harness.detectChanges();
    text = await confirmText();
    expect(text).toContain('Living people will not show at all.');
    expect(text).toContain('No source files will show.');
  });

  it('fills the masked fields from a preset, shows Custom after a change by hand, supports Discard, and saves both audiences', async () => {
    await open(false, visitorsDefault);
    expect(root.textContent).toContain('Living people');

    const surnamePreset = Array.from(root.querySelectorAll<HTMLButtonElement>('button[aria-pressed]')).find((b) =>
      b.textContent?.includes('Surname only'),
    )!;
    expect(surnamePreset.getAttribute('aria-pressed')).toBe('true');
    expect(root.textContent).toContain('Living Reyes');

    clickPreset('Initial and surname');
    harness.detectChanges();
    expect(root.textContent).toContain('E. Reyes');
    expect(root.textContent).toContain('Unsaved changes');

    findButton(root, 'Customize details')!.click();
    harness.detectChanges();
    root.querySelector<HTMLElement>('#visitors-photo')!.click();
    harness.detectChanges();
    expect(root.textContent).toContain('Custom');

    findButton(root, 'Save')!.click();
    const put = await pendingRequest(http, '/api/admin/access/living');
    expect(put.request.method).toBe('PUT');
    expect(put.request.body).toEqual({
      visitors: { ...visitorsDefault, givenName: 'initial', photo: true },
      viewers: viewersDefault,
      recentDeathYears: null,
    });
    put.flush({ code: 'invalid_value', message: 'Unknown level.' }, { status: 400, statusText: 'Bad Request' });
    harness.detectChanges();
    expect(root.querySelector('[role="alert"]')!.textContent).toContain('Unknown level.');

    // Discard restores the saved settings.
    findButton(root, 'Discard')!.click();
    harness.detectChanges();
    expect(root.textContent).toContain('Living Reyes');
    expect(findButton(root, 'Discard')).toBeUndefined();
  });

  it('keeps Save disabled until a living-people setting changes', async () => {
    await open(false, visitorsDefault, { ...viewersDefault, level: 'hidden' });
    expect(findButton(root, 'Save')!.disabled).toBe(true);

    root.querySelector<HTMLElement>('#visitors-level-hidden')!.click();
    harness.detectChanges();
    expect(findButton(root, 'Save')!.disabled).toBe(false);

    findButton(root, 'Save')!.click();
    const put = await pendingRequest(http, '/api/admin/access/living');
    expect(put.request.body).toEqual({
      visitors: { ...visitorsDefault, level: 'hidden' },
      viewers: { ...viewersDefault, level: 'hidden' },
      recentDeathYears: null,
    });
    put.flush(null, noContent);
    harness.detectChanges();
    expect(findButton(root, 'Save')!.disabled).toBe(true);
    expect(root.textContent).toContain('Saved');
  });

  it('sends the old public access address to the Access page', async () => {
    await open(false, undefined, undefined, '/admin/public-access');
    expect(TestBed.inject(Router).url).toBe('/admin/access');
    expect(root.textContent).toContain('Public access');
  });

  it('warns before navigating away with unsaved changes', async () => {
    await open(false, visitorsDefault);
    clickPreset('Anonymous');
    harness.detectChanges();

    const router = TestBed.inject(Router);
    const blocked = router.navigateByUrl('/admin/users');
    await dialogDrawn(confirmDialog);
    const dialog = document.body.querySelector(confirmDialog)!;
    expect(dialog.textContent).toContain('Leave without saving?');

    findButton(dialog, 'Cancel')!.click();
    TestBed.tick();
    await vi.waitFor(() => expect(document.body.querySelector(confirmDialog)).toBeNull());
    expect(await blocked).toBe(false);
    expect(router.url).toBe('/admin/access');

    const leaving = router.navigateByUrl('/admin/users');
    await dialogDrawn(confirmDialog);
    findButton(document.body.querySelector(confirmDialog)!, 'Leave')!.click();
    TestBed.tick();
    (await pendingRequest(http, '/api/auth/me')).flush({ userId: 'u1', userName: 'owner', role: 'admin' });
    (await openRequest(http, (r) => r.url === '/api/admin/users')).flush({ results: [], total: 0, page: 1, pageSize: 50, rolesFromGroups: false, facets: { role: { admin: 0, editor: 0, viewer: 0, none: 0 } } });
    expect(await leaving).toBe(true);
    expect(router.url).toBe('/admin/users');
  });

  it('stages server defaults when Reset to defaults is clicked and hides the button once at defaults', async () => {
    await open(false, { ...visitorsDefault, level: 'hidden' }, { ...viewersDefault, sourceFiles: false });
    expect(findButton(root, 'Reset to defaults')).toBeTruthy();
    expect(findButton(root, 'Save')!.disabled).toBe(true);

    findButton(root, 'Reset to defaults')!.click();
    harness.detectChanges();
    expect(findButton(root, 'Reset to defaults')).toBeUndefined();
    expect(findButton(root, 'Save')!.disabled).toBe(false);
    expect(root.textContent).toContain('Living Reyes');

    findButton(root, 'Save')!.click();
    const put = await pendingRequest(http, '/api/admin/access/living');
    expect(put.request.body).toEqual({ visitors: visitorsDefault, viewers: viewersDefault, recentDeathYears: null });
    put.flush(null, noContent);
  });

  it('keeps an already-selected segmented option active when clicked again', async () => {
    await open(false, visitorsDefault);
    const masked = root.querySelector<HTMLButtonElement>('#visitors-level-masked')!;
    expect(masked.getAttribute('data-state')).toBe('on');

    masked.click();
    harness.detectChanges();
    expect(masked.getAttribute('data-state')).toBe('on');
    expect(masked.getAttribute('aria-pressed')).toBe('true');
  });

  it('does not block navigating to /signed-out after the session is cleared', async () => {
    await open(false, visitorsDefault);
    clickPreset('Anonymous');
    harness.detectChanges();

    TestBed.inject(SessionService).user.set(null);
    const router = TestBed.inject(Router);
    expect(await router.navigateByUrl('/signed-out')).toBe(true);
    expect(document.body.querySelector(confirmDialog)).toBeNull();
    expect(router.url).toBe('/signed-out');
  });

  it('saves the recent-deaths number with the living people settings and unsets it when emptied', async () => {
    await open(false, visitorsDefault);
    expect(recentDeathField().value).toBe('');
    expect(findButton(root, 'Save')!.disabled).toBe(true);

    typeRecentDeaths('25');
    expect(root.textContent).toContain('Unsaved changes');
    findButton(root, 'Save')!.click();
    const put = await pendingRequest(http, '/api/admin/access/living');
    expect(put.request.method).toBe('PUT');
    expect(put.request.body).toEqual({ visitors: visitorsDefault, viewers: viewersDefault, recentDeathYears: 25 });
    put.flush(null, noContent);
    harness.detectChanges();
    expect(findButton(root, 'Save')!.disabled).toBe(true);

    typeRecentDeaths('');
    findButton(root, 'Save')!.click();
    const cleared = await pendingRequest(http, '/api/admin/access/living');
    expect(cleared.request.body).toEqual({ visitors: visitorsDefault, viewers: viewersDefault, recentDeathYears: null });
    cleared.flush(null, noContent);
  });

  it('shows the saved recent-deaths number again after Discard', async () => {
    await open(false, visitorsDefault, viewersDefault, '/admin/access', 40);
    expect(recentDeathField().value).toBe('40');
    typeRecentDeaths('12');
    findButton(root, 'Discard')!.click();
    harness.detectChanges();
    expect(recentDeathField().value).toBe('40');
  });

  it('refuses a recent-deaths number outside 1 to 110 before saving', async () => {
    await open(false, visitorsDefault);
    for (const text of ['0', '111', '2.5', '1e', 'abc']) {
      typeRecentDeaths(text);
      expect(root.textContent).toContain(recentDeaths);
      expect(findButton(root, 'Save')!.disabled).toBe(true);
    }
    http.expectNone('/api/admin/access/living');

    typeRecentDeaths('110');
    expect(root.textContent).not.toContain(recentDeaths);
    expect(findButton(root, 'Save')!.disabled).toBe(false);
  });

  it('says that copies persist when asking to turn public access on', async () => {
    await open(false);
    publicSwitch().click();
    await dialogDrawn(confirmDialog);
    expect(document.body.querySelector(confirmDialog)!.textContent).toContain(copiesPersist);
  });

  it('asks before saving a looser visitor level while public access is on and saves nothing on Cancel', async () => {
    await open(true, visitorsDefault);
    root.querySelector<HTMLElement>('#visitors-level-visible')!.click();
    harness.detectChanges();
    findButton(root, 'Save')!.click();
    await dialogDrawn(confirmDialog);
    const dialog = document.body.querySelector(confirmDialog)!;
    expect(dialog.textContent).toContain('Show visitors more?');
    expect(dialog.textContent).toContain(copiesPersist);
    http.expectNone('/api/admin/access/living');

    findButton(dialog, 'Cancel')!.click();
    TestBed.tick();
    await vi.waitFor(() => expect(document.body.querySelector(confirmDialog)).toBeNull());
    http.expectNone('/api/admin/access/living');
    harness.detectChanges();
    expect(root.textContent).toContain('Unsaved changes');

    findButton(root, 'Save')!.click();
    await dialogDrawn(confirmDialog);
    findButton(document.body.querySelector(confirmDialog)!, 'Save')!.click();
    const put = await pendingRequest(http, '/api/admin/access/living');
    expect((put.request.body as { visitors: AudienceSettingsView }).visitors.level).toBe('visible');
    put.flush(null, noContent);
  });

  it('saves a tighter visitor level, a viewer change, and any change while public access is off without asking', async () => {
    const saveWithoutAsking = async (): Promise<void> => {
      findButton(root, 'Save')!.click();
      expect(document.body.querySelector(confirmDialog)).toBeNull();
      (await pendingRequest(http, '/api/admin/access/living')).flush(null, noContent);
      harness.detectChanges();
    };

    await open(true);
    root.querySelector<HTMLElement>('#visitors-level-hidden')!.click();
    harness.detectChanges();
    await saveWithoutAsking();

    root.querySelector<HTMLButtonElement>('button[hlmTabsTrigger="viewers"]')!.click();
    harness.detectChanges();
    root.querySelector<HTMLElement>('#viewers-level-hidden')!.click();
    harness.detectChanges();
    await saveWithoutAsking();
  });

  it('saves a looser visitor level without asking while public access is off', async () => {
    await open(false, visitorsDefault);
    root.querySelector<HTMLElement>('#visitors-level-visible')!.click();
    harness.detectChanges();
    findButton(root, 'Save')!.click();
    expect(document.body.querySelector(confirmDialog)).toBeNull();
    (await pendingRequest(http, '/api/admin/access/living')).flush(null, noContent);
  });
});
