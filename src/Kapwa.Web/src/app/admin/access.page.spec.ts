import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Router, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { expect, vi } from 'vitest';
import { routes } from '../app.routes';
import { copiesPersist, memosNotListed } from './access-summary';
import { IssueUpdates } from '../core/issue-updates';
import { AudienceSettingsView, IssueCounts } from '../core/models';
import { SessionService } from '../core/session.service';
import { confirmDialog, dialogDrawn, findButton, hostConfirmations, noContent } from '../testing/dialog';
import { openRequest, pendingRequest } from '../testing/http';

const publicDefault: AudienceSettingsView = { level: 'masked', sourceFiles: false, memos: false };
const guestsInFull: AudienceSettingsView = { level: 'visible', sourceFiles: true, memos: true };

describe('AccessPage', () => {
  let http: HttpTestingController;
  let harness: RouterTestingHarness;
  let root: HTMLElement;

  async function open(
    publicAccess: boolean,
    publicSettings: AudienceSettingsView = { ...publicDefault, level: 'visible' },
    guests: AudienceSettingsView = guestsInFull,
    url = '/admin/access',
    recentDeathYears: number | null = null,
    infersDeaths = false,
  ): Promise<void> {
    const navigation = harness.navigateByUrl(url);
    (await pendingRequest(http, '/api/auth/me')).flush({ userId: 'u1', userName: 'owner', role: 'admin' });
    (await pendingRequest(http, '/api/admin/access')).flush({
      publicAccess,
      public: publicSettings,
      guests,
      recentDeathYears,
      infersDeaths,
      inferredDeaths: 7,
      defaults: { public: publicDefault, guests: guestsInFull, infersDeaths: false },
    });
    await navigation;
    harness.detectChanges();
    (await pendingRequest(http, '/api/admin/shared-passwords')).flush([]);
    harness.detectChanges();
    root = harness.routeNativeElement as HTMLElement;
  }

  function publicSwitch(): HTMLButtonElement {
    return root.querySelector<HTMLButtonElement>('#public-access-switch')!;
  }

  function click(selector: string): void {
    root.querySelector<HTMLElement>(selector)!.click();
    harness.detectChanges();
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

  it('says that viewers, editors and admins always see everyone', async () => {
    await open(false);
    expect(root.textContent).toContain('Viewers, editors and admins always see everyone. People whose life status is unknown count as living.');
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

  it('describes the saved public level when asking to turn public access on', async () => {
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

    await open(false, publicDefault);
    let text = await confirmText();
    expect(text).toContain("Living people will show as 'Living' and their surname, with their sex and family ties.");
    expect(text).toContain('No source files will show.');
    expect(text).not.toContain('living people included');

    // An edit not yet saved does not change what the dialog describes.
    click('#public-source-files');
    expect(await confirmText()).toContain('No source files will show.');

    // Once saved, it does.
    findButton(root, 'Save')!.click();
    (await pendingRequest(http, '/api/admin/access/living')).flush(null, noContent);
    harness.detectChanges();
    text = await confirmText();
    expect(text).toContain('Source files will show.');
    expect(text).not.toContain('No source files will show.');
  });

  it('offers Visible or Masked and source files and memos for each audience and saves both', async () => {
    await open(false, publicDefault);

    const audiences = Array.from(root.querySelectorAll('app-audience-fields'));
    expect(audiences).toHaveLength(2);
    for (const fields of audiences) {
      const options = Array.from(fields.querySelectorAll('button[aria-pressed]')).map((button) => button.textContent!.trim());
      expect(options).toEqual(['Visible', 'Masked']);
      expect(fields.querySelectorAll('button[role="switch"]')).toHaveLength(2);
      expect(fields.textContent).toContain('Source files');
      expect(fields.textContent).toContain('Memos');
    }
    expect(root.querySelector('[role="checkbox"]')).toBeNull();
    expect(root.textContent).not.toContain('Preset');
    expect(root.textContent).not.toContain('Customize details');

    click('#public-source-files');
    click('#public-memos');
    click('button[hlmTabsTrigger="guests"]');
    click('#guests-level-masked');
    click('#guests-memos');
    findButton(root, 'Save')!.click();
    const put = await pendingRequest(http, '/api/admin/access/living');
    expect(put.request.method).toBe('PUT');
    expect(put.request.body).toStrictEqual({
      public: { level: 'masked', sourceFiles: true, memos: true },
      guests: { level: 'masked', sourceFiles: true, memos: false },
      recentDeathYears: null,
      infersDeaths: false,
    });
    put.flush({ code: 'invalid_value', message: 'Unknown level.' }, { status: 400, statusText: 'Bad Request' });
    harness.detectChanges();
    expect(root.querySelector('[role="alert"]')!.textContent).toContain('Unknown level.');

    // Discard restores the saved settings.
    findButton(root, 'Discard')!.click();
    harness.detectChanges();
    expect(findButton(root, 'Discard')).toBeUndefined();
    expect(root.querySelector('#guests-level-visible')!.getAttribute('aria-pressed')).toBe('true');
    expect(root.querySelector('#public-source-files')!.getAttribute('aria-checked')).toBe('false');
    expect(root.querySelector('#public-memos')!.getAttribute('aria-checked')).toBe('false');
  });

  it('sets the public and guests, each on a tab, and calls nobody a visitor', async () => {
    await open(true, publicDefault);
    const tabs = Array.from(root.querySelectorAll('button[hlmTabsTrigger]')).map((tab) => tab.querySelector('span')!.textContent!.trim());
    expect(tabs).toEqual(['Public', 'Guests']);

    click('#public-level-visible');
    click('button[hlmTabsTrigger="guests"]');
    click('#guests-level-masked');
    expect(root.textContent).not.toMatch(/visitor/i);

    findButton(root, 'Save')!.click();
    await dialogDrawn(confirmDialog);
    const dialog = document.body.querySelector(confirmDialog)!;
    expect(dialog.textContent).toContain('Show the public more?');
    expect(dialog.textContent).not.toMatch(/visitor/i);
    findButton(dialog, 'Save')!.click();
    const put = await pendingRequest(http, '/api/admin/access/living');
    expect(put.request.body).toMatchObject({ public: { level: 'visible' }, guests: { level: 'masked' } });
    put.flush(null, noContent);
  });

  it('shows how a masked person reads and links to Issues, only for a masked audience', async () => {
    await open(false, publicDefault);
    const publicFields = root.querySelector('app-audience-fields')!;
    const link = publicFields.querySelector<HTMLAnchorElement>('a[href="/issues"]')!;
    expect(link.textContent!.trim()).toBe('Issues');
    expect(publicFields.textContent).toContain('Citations about living people show unless they are private.');
    expect(root.querySelector('app-audience-preview')!.textContent).toContain('Living Reyes');
    expect(root.querySelectorAll('app-audience-fields')[1].querySelector('a[href="/issues"]')).toBeNull();

    click('#public-memos');
    expect(publicFields.textContent).toContain('Citations and memos about living people show unless they are private.');
    const memoRow = () =>
      Array.from(root.querySelectorAll('app-audience-preview dl > div')).find((row) => row.textContent!.includes('Memos'))!.textContent;
    expect(memoRow()).toContain('Shown');
    click('#public-memos');
    expect(memoRow()).toContain('Hidden');

    click('#public-level-visible');
    expect(publicFields.querySelector('a[href="/issues"]')).toBeNull();
    expect(root.querySelector('app-audience-preview')!.textContent).toContain('Elena Reyes');
  });

  it('reads a stored level it does not know as Masked', async () => {
    const stored = { level: 'obscured', sourceFiles: false, memos: false } as unknown as AudienceSettingsView;
    await open(false, stored);
    expect(root.querySelector('#public-level-masked')!.getAttribute('aria-pressed')).toBe('true');
    expect(root.querySelector('app-audience-preview')!.textContent).toContain('Living Reyes');
    expect(findButton(root, 'Save')!.disabled).toBe(true);

    click('#public-source-files');
    findButton(root, 'Save')!.click();
    const put = await pendingRequest(http, '/api/admin/access/living');
    expect((put.request.body as { public: AudienceSettingsView }).public).toStrictEqual({ level: 'masked', sourceFiles: true, memos: false });
    put.flush(null, noContent);
  });

  it('keeps Save disabled until a living-people setting changes', async () => {
    await open(false, { ...publicDefault, level: 'visible' });
    expect(findButton(root, 'Save')!.disabled).toBe(true);

    click('#public-level-masked');
    expect(findButton(root, 'Save')!.disabled).toBe(false);

    findButton(root, 'Save')!.click();
    const put = await pendingRequest(http, '/api/admin/access/living');
    expect(put.request.body).toEqual({
      public: publicDefault,
      guests: guestsInFull,
      recentDeathYears: null,
      infersDeaths: false,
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
    await open(false, publicDefault);
    click('#public-source-files');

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
    (await openRequest(http, (r) => r.url === '/api/admin/users')).flush({ results: [], total: 0, page: 1, pageSize: 50, rolesFromGroups: false, facets: { role: { admin: 0, editor: 0, viewer: 0, guest: 0, none: 0 } } });
    expect(await leaving).toBe(true);
    expect(router.url).toBe('/admin/users');
  });

  it('stages server defaults when Reset to defaults is clicked and hides the button once at defaults', async () => {
    await open(false, { ...publicDefault, level: 'visible' }, { ...guestsInFull, sourceFiles: false });
    expect(findButton(root, 'Reset to defaults')).toBeTruthy();
    expect(findButton(root, 'Save')!.disabled).toBe(true);

    findButton(root, 'Reset to defaults')!.click();
    harness.detectChanges();
    expect(findButton(root, 'Reset to defaults')).toBeUndefined();
    expect(findButton(root, 'Save')!.disabled).toBe(false);
    expect(root.textContent).toContain('Living Reyes');

    findButton(root, 'Save')!.click();
    const put = await pendingRequest(http, '/api/admin/access/living');
    expect(put.request.body).toEqual({ public: publicDefault, guests: guestsInFull, recentDeathYears: null, infersDeaths: false });
    put.flush(null, noContent);
  });

  it('keeps an already-selected segmented option active when clicked again', async () => {
    await open(false, publicDefault);
    const masked = root.querySelector<HTMLButtonElement>('#public-level-masked')!;
    expect(masked.getAttribute('data-state')).toBe('on');

    masked.click();
    harness.detectChanges();
    expect(masked.getAttribute('data-state')).toBe('on');
    expect(masked.getAttribute('aria-pressed')).toBe('true');
  });

  it('does not block navigating to /signed-out after the session is cleared', async () => {
    await open(false, publicDefault);
    click('#public-source-files');

    TestBed.inject(SessionService).user.set(null);
    const router = TestBed.inject(Router);
    expect(await router.navigateByUrl('/signed-out')).toBe(true);
    expect(document.body.querySelector(confirmDialog)).toBeNull();
    expect(router.url).toBe('/signed-out');
  });

  it('saves the recent-deaths number with the living people settings and unsets it when emptied', async () => {
    await open(false, publicDefault);
    expect(recentDeathField().value).toBe('');
    expect(findButton(root, 'Save')!.disabled).toBe(true);

    typeRecentDeaths('25');
    expect(root.textContent).toContain('Unsaved changes');
    findButton(root, 'Save')!.click();
    const put = await pendingRequest(http, '/api/admin/access/living');
    expect(put.request.method).toBe('PUT');
    expect(put.request.body).toEqual({ public: publicDefault, guests: guestsInFull, recentDeathYears: 25, infersDeaths: false });
    put.flush(null, noContent);
    harness.detectChanges();
    expect(findButton(root, 'Save')!.disabled).toBe(true);

    typeRecentDeaths('');
    findButton(root, 'Save')!.click();
    const cleared = await pendingRequest(http, '/api/admin/access/living');
    expect(cleared.request.body).toEqual({ public: publicDefault, guests: guestsInFull, recentDeathYears: null, infersDeaths: false });
    cleared.flush(null, noContent);
  });

  it('shows the saved recent-deaths number again after Discard', async () => {
    await open(false, publicDefault, guestsInFull, '/admin/access', 40);
    expect(recentDeathField().value).toBe('40');
    typeRecentDeaths('12');
    findButton(root, 'Discard')!.click();
    harness.detectChanges();
    expect(recentDeathField().value).toBe('40');
  });

  it('asks before inferring deaths for the public, saying how many people it shows, and not before stopping', async () => {
    await open(true, publicDefault);
    expect(root.textContent).toContain('This applies to 7 people now.');
    const infers = () => root.querySelector<HTMLButtonElement>('#infers-deaths')!;
    expect(infers().getAttribute('aria-checked')).toBe('false');

    click('#infers-deaths');
    findButton(root, 'Save')!.click();
    await dialogDrawn(confirmDialog);
    const dialog = document.body.querySelector(confirmDialog)!;
    expect(dialog.textContent).toContain('put their birth more than 110 years ago: 7 people now.');
    http.expectNone('/api/admin/access/living');
    findButton(dialog, 'Save')!.click();
    const on = await pendingRequest(http, '/api/admin/access/living');
    expect(on.request.body).toEqual({ public: publicDefault, guests: guestsInFull, recentDeathYears: null, infersDeaths: true });
    on.flush(null, noContent);
    TestBed.tick();
    await vi.waitFor(() => expect(document.body.querySelector(confirmDialog)).toBeNull());
    harness.detectChanges();
    expect(findButton(root, 'Save')!.disabled).toBe(true);

    click('#infers-deaths');
    findButton(root, 'Discard')!.click();
    harness.detectChanges();
    expect(infers().getAttribute('aria-checked')).toBe('true');

    findButton(root, 'Reset to defaults')!.click();
    harness.detectChanges();
    expect(infers().getAttribute('aria-checked')).toBe('false');
    findButton(root, 'Save')!.click();
    const off = await pendingRequest(http, '/api/admin/access/living');
    expect(off.request.body).toEqual({ public: publicDefault, guests: guestsInFull, recentDeathYears: null, infersDeaths: false });
    off.flush(null, noContent);
  });

  it('says that inferred deaths show, without how many, once the recent-deaths number is not the one they were counted with', async () => {
    await open(true, publicDefault);
    click('#infers-deaths');
    typeRecentDeaths('25');
    expect(root.textContent).not.toContain('This applies to');
    findButton(root, 'Save')!.click();
    await dialogDrawn(confirmDialog);
    const asked = document.body.querySelector(confirmDialog)!;
    expect(asked.textContent).toContain('put their birth more than 110 years ago.');
    findButton(asked, 'Save')!.click();
    (await pendingRequest(http, '/api/admin/access/living')).flush(null, noContent);
    TestBed.tick();
    await vi.waitFor(() => expect(document.body.querySelector(confirmDialog)).toBeNull());
    harness.detectChanges();

    publicSwitch().click();
    (await pendingRequest(http, '/api/admin/access')).flush(null, noContent);
    harness.detectChanges();
    publicSwitch().click();
    await dialogDrawn(confirmDialog);
    const turningOn = document.body.querySelector(confirmDialog)!;
    expect(turningOn.textContent).toContain('put their birth more than 110 years ago.');
    expect(turningOn.textContent).not.toContain('7 people now');
  });

  it('refuses a recent-deaths number outside 1 to 110 before saving', async () => {
    await open(false, publicDefault);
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

  it.each(['masked', 'visible'] as const)(
    'says how many open privacy issues there are before public access is turned on, with the public %s',
    async (level) => {
      const answerCounts = async (counts: IssueCounts): Promise<void> => {
        (await pendingRequest(http, '/api/issues/counts')).flush(counts);
        harness.detectChanges();
      };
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
      const card = () => root.querySelector('[aria-labelledby="public-access-heading"]')!;

      await open(false, { ...publicDefault, level });
      await answerCounts({ open: 15, openPrivacy: 12 });
      const notice = card().querySelector('[role="status"]')!;
      expect(notice.textContent!.trim()).toBe('12 open privacy issues may show living people. Check them in Issues.');
      expect(notice.querySelector('a')!.getAttribute('href')).toBe('/issues');
      expect(await confirmText()).toContain(`12 open privacy issues may show living people. ${copiesPersist}`);

      TestBed.inject(IssueUpdates).bump();
      await answerCounts({ open: 4, openPrivacy: 1 });
      expect(card().querySelector('[role="status"]')!.textContent!.trim()).toBe(
        '1 open privacy issue may show living people. Check it in Issues.',
      );

      TestBed.inject(IssueUpdates).bump();
      await answerCounts({ open: 3, openPrivacy: 0 });
      expect(card().querySelector('[role="status"]')).toBeNull();
      expect(await confirmText()).not.toContain('issue');
    },
  );

  it('says that Issues lists memos only once they are saved as shown, until they are', async () => {
    await open(true, publicDefault);
    const hint = () => root.querySelector('app-audience-fields')!.textContent;
    expect(hint()).not.toContain('once you save');
    click('#public-memos');
    expect(hint()).toContain('Issues, which lists the memos once you save.');

    findButton(root, 'Save')!.click();
    await dialogDrawn(confirmDialog);
    const dialog = document.body.querySelector(confirmDialog)!;
    expect(dialog.textContent).toContain(memosNotListed);
    findButton(dialog, 'Save')!.click();
    (await pendingRequest(http, '/api/admin/access/living')).flush(null, noContent);
    harness.detectChanges();
    expect(hint()).toContain('Citations and memos about living people');
    expect(hint()).not.toContain('once you save');
  });

  it('does not say that memos are unlisted when masked guests already read them', async () => {
    await open(true, publicDefault, { ...guestsInFull, level: 'masked' });
    click('#public-memos');
    expect(root.querySelector('app-audience-fields')!.textContent).not.toContain('once you save');
    findButton(root, 'Save')!.click();
    await dialogDrawn(confirmDialog);
    expect(document.body.querySelector(confirmDialog)!.textContent).not.toContain(memosNotListed);
  });

  it('asks before saving a looser public level while public access is on and saves nothing on Cancel', async () => {
    await open(true, publicDefault);
    root.querySelector<HTMLElement>('#public-level-visible')!.click();
    harness.detectChanges();
    findButton(root, 'Save')!.click();
    await dialogDrawn(confirmDialog);
    const dialog = document.body.querySelector(confirmDialog)!;
    expect(dialog.textContent).toContain('Show the public more?');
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
    expect((put.request.body as { public: AudienceSettingsView }).public.level).toBe('visible');
    put.flush(null, noContent);
  });

  it('saves a tighter public level, a guest change, and any change while public access is off without asking', async () => {
    const saveWithoutAsking = async (): Promise<void> => {
      findButton(root, 'Save')!.click();
      expect(document.body.querySelector(confirmDialog)).toBeNull();
      (await pendingRequest(http, '/api/admin/access/living')).flush(null, noContent);
      harness.detectChanges();
    };

    await open(true);
    click('#public-level-masked');
    await saveWithoutAsking();

    click('button[hlmTabsTrigger="guests"]');
    click('#guests-level-masked');
    await saveWithoutAsking();
  });

  it('saves a looser public level without asking while public access is off', async () => {
    await open(false, publicDefault);
    root.querySelector<HTMLElement>('#public-level-visible')!.click();
    harness.detectChanges();
    findButton(root, 'Save')!.click();
    expect(document.body.querySelector(confirmDialog)).toBeNull();
    expect(root.textContent).toContain('Public access is off — these settings apply once turned on.');
    (await pendingRequest(http, '/api/admin/access/living')).flush(null, noContent);
  });

  it('loads the settings when Try again is pressed after a failure', async () => {
    const navigation = harness.navigateByUrl('/admin/access');
    (await pendingRequest(http, '/api/auth/me')).flush({ userId: 'u1', userName: 'owner', role: 'admin' });
    (await pendingRequest(http, '/api/admin/access')).flush(null, { status: 500, statusText: 'Server Error' });
    await navigation;
    harness.detectChanges();
    root = harness.routeNativeElement as HTMLElement;
    expect(root.querySelector('h1')?.textContent).toBe('Access');
    expect(root.querySelector('[role="alert"]')?.textContent).toContain('Could not load the settings.');

    findButton(root, 'Try again')!.click();
    harness.detectChanges();
    expect(publicSwitch()).toBeNull();
    expect(root.textContent).not.toContain('Could not load the settings.');

    (await pendingRequest(http, '/api/admin/access')).flush({
      publicAccess: true,
      public: publicDefault,
      guests: guestsInFull,
      recentDeathYears: 20,
      infersDeaths: false,
      inferredDeaths: 0,
      defaults: { public: publicDefault, guests: guestsInFull, infersDeaths: false },
    });
    harness.detectChanges();
    (await pendingRequest(http, '/api/admin/shared-passwords')).flush([]);
    harness.detectChanges();
    expect(publicSwitch().getAttribute('aria-checked')).toBe('true');
    expect(recentDeathField().value).toBe('20');
    expect(findButton(root, 'Save')!.disabled).toBe(true);
  });
});
