import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Router, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { expect, vi } from 'vitest';
import { routes } from '../app.routes';
import { AudienceSettingsView } from '../core/models';
import { SessionService } from '../core/session.service';
import { dialogDrawn, findButton, noContent } from '../testing/dialog';
import { pendingRequest } from '../testing/http';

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
  ): Promise<void> {
    const navigation = harness.navigateByUrl(url);
    (await pendingRequest(http, '/api/auth/me')).flush({ userId: 'u1', userName: 'owner', role: 'admin' });
    (await pendingRequest(http, '/api/admin/access')).flush({ publicAccess, visitors, viewers });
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

  it('describes the saved visitor level when asking to turn public access on', async () => {
    const confirmText = async (): Promise<string> => {
      findButton(root, 'Turn on')!.click();
      await dialogDrawn('app-confirm-dialog');
      const dialog = document.body.querySelector('app-confirm-dialog')!;
      const text = dialog.textContent ?? '';
      findButton(dialog, 'Cancel')!.click();
      TestBed.tick();
      await vi.waitFor(() => expect(document.body.querySelector('app-confirm-dialog')).toBeNull());
      return text;
    };

    await open(false, visitorsDefault);
    let text = await confirmText();
    expect(text).toContain("Living people will show as 'Living' and their surname, with their relationships and nothing else.");
    expect(text).toContain('No source files will show.');
    expect(text).not.toContain('living people included');

    // An edit not yet saved does not change what the dialog describes.
    const level = root.querySelector<HTMLSelectElement>('#visitors-level')!;
    level.value = 'hidden';
    level.dispatchEvent(new Event('change'));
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

  it('fills the masked fields from a preset, shows Custom after a change by hand and saves both audiences', async () => {
    await open(false, visitorsDefault);
    // The control a label names, within the block of Visitors or Viewers.
    const labelled = (audience: string, text: string) => {
      const label = Array.from(root.querySelectorAll<HTMLLabelElement>(`section[aria-labelledby="${audience.toLowerCase()}-heading"] label`)).find(
        (l) => l.textContent?.trim() === text,
      )!;
      return root.querySelector<HTMLElement>(`#${label.htmlFor}`)!;
    };
    expect(root.textContent).toContain('Living people');
    expect(labelled('Visitors', 'Preset')).toBeTruthy();
    expect((labelled('Visitors', 'Preset') as HTMLSelectElement).selectedOptions[0].textContent?.trim()).toBe('Surname only');
    expect(root.querySelector('#viewers-given-name')).toBeNull();
    expect(root.querySelector('#viewers-source-files')).not.toBeNull();

    const preset = labelled('Visitors', 'Preset') as HTMLSelectElement;
    preset.value = 'initial-and-surname';
    preset.dispatchEvent(new Event('change'));
    harness.detectChanges();
    expect((labelled('Visitors', 'Given name') as HTMLSelectElement).value).toBe('initial');
    expect((labelled('Visitors', 'Surname') as HTMLSelectElement).value).toBe('full');

    labelled('Visitors', 'Photo').click();
    harness.detectChanges();
    expect((labelled('Visitors', 'Preset') as HTMLSelectElement).selectedOptions[0].textContent?.trim()).toBe('Custom');

    findButton(root, 'Save')!.click();
    const put = await pendingRequest(http, '/api/admin/access/living');
    expect(put.request.method).toBe('PUT');
    expect(put.request.body).toEqual({
      visitors: { ...visitorsDefault, givenName: 'initial', photo: true },
      viewers: viewersDefault,
    });
    put.flush({ code: 'invalid_value', message: 'Unknown level.' }, { status: 400, statusText: 'Bad Request' });
    harness.detectChanges();
    expect(root.querySelector('[role="alert"]')!.textContent).toContain('Unknown level.');
  });

  it('sends the settings as loaded when saved without a change', async () => {
    await open(false, visitorsDefault, { ...viewersDefault, level: 'hidden' });
    findButton(root, 'Save')!.click();
    const put = await pendingRequest(http, '/api/admin/access/living');
    expect(put.request.body).toEqual({ visitors: visitorsDefault, viewers: { ...viewersDefault, level: 'hidden' } });
    put.flush(null, noContent);
  });

  it('sends the old public access address to the Access page', async () => {
    await open(false, undefined, undefined, '/admin/public-access');
    expect(TestBed.inject(Router).url).toBe('/admin/access');
    expect(root.textContent).toContain('Public access');
  });
});
