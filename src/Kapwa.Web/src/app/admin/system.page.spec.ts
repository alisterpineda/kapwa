import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Router, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { expect, vi } from 'vitest';
import { routes } from '../app.routes';
import { AdminMapsView } from '../core/models';
import { Site } from '../core/site';
import { confirmDialog, dialogDrawn, findButton, hostConfirmations, noContent } from '../testing/dialog';
import { pendingRequest } from '../testing/http';

const openFreeMap = {
  openFreeMapLightStyleUrl: 'https://tiles.openfreemap.org/styles/positron',
  openFreeMapDarkStyleUrl: 'https://tiles.openfreemap.org/styles/dark',
};
const noMaps: AdminMapsView = { enabled: false, lightStyleUrl: null, darkStyleUrl: null, styleUrlMax: 500, ...openFreeMap, defaults: { enabled: false, lightStyleUrl: null, darkStyleUrl: null } };

describe('SystemPage', () => {
  let http: HttpTestingController;
  let harness: RouterTestingHarness;
  let root: HTMLElement;

  async function open(siteName: string | null, maps: AdminMapsView = noMaps): Promise<void> {
    const navigation = harness.navigateByUrl('/admin/system');
    (await pendingRequest(http, '/api/auth/me')).flush({ userId: 'u1', userName: 'owner', role: 'admin' });
    (await pendingRequest(http, '/api/admin/system')).flush({ siteName, defaultSiteName: 'Kapwa', siteNameMax: 60, maps });
    await navigation;
    harness.detectChanges();
    root = harness.routeNativeElement as HTMLElement;
  }

  function field(): HTMLInputElement {
    return root.querySelector<HTMLInputElement>('#site-name')!;
  }

  function type(text: string): void {
    const input = field();
    input.value = text;
    input.dispatchEvent(new Event('input'));
    harness.detectChanges();
  }

  function mapsForm(): HTMLElement {
    return root.querySelector<HTMLElement>('form[aria-labelledby="maps-heading"]')!;
  }

  function mapsSwitch(): HTMLElement {
    return mapsForm().querySelector<HTMLElement>('[role="switch"]')!;
  }

  function styleField(theme: 'light' | 'dark'): HTMLInputElement {
    return mapsForm().querySelector<HTMLInputElement>(`#map-${theme}-style`)!;
  }

  function typeStyle(theme: 'light' | 'dark', text: string): void {
    const input = styleField(theme);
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

  it('starts empty with the default as placeholder, and saves the trimmed name across the app at once', async () => {
    await open(null);
    expect(field().value).toBe('');
    expect(field().placeholder).toBe('Kapwa');
    expect(field().maxLength).toBe(60);
    expect(findButton(root, 'Save')!.disabled).toBe(true);

    type('  The Reyes Family  ');
    expect(root.textContent).toContain('Unsaved changes');
    findButton(root, 'Save')!.click();
    const put = await pendingRequest(http, '/api/admin/system');
    expect(put.request.method).toBe('PUT');
    expect(put.request.body).toEqual({ siteName: 'The Reyes Family' });
    put.flush(null, noContent);
    harness.detectChanges();

    expect(field().value).toBe('The Reyes Family');
    expect(root.textContent).toContain('Saved');
    expect(root.textContent).not.toContain('Unsaved changes');
    expect(findButton(root, 'Save')!.disabled).toBe(true);
    expect(TestBed.inject(Site).name()).toBe('The Reyes Family');
  });

  it('unsets the name when the field is emptied, and the default shows again', async () => {
    await open('The Reyes Family');
    TestBed.inject(Site).name.set('The Reyes Family');

    type('   ');
    findButton(root, 'Save')!.click();
    const put = await pendingRequest(http, '/api/admin/system');
    expect(put.request.body).toEqual({ siteName: null });
    put.flush(null, noContent);
    harness.detectChanges();

    expect(field().value).toBe('');
    expect(findButton(root, 'Save')!.disabled).toBe(true);
    expect(TestBed.inject(Site).name()).toBe('Kapwa');
  });

  it('brings the saved name back on Discard', async () => {
    await open('The Reyes Family');

    type('Other');
    findButton(root, 'Discard')!.click();
    harness.detectChanges();
    expect(field().value).toBe('The Reyes Family');
    expect(findButton(root, 'Discard')).toBeUndefined();
    http.expectNone('/api/admin/system');
  });

  it('shows why a save was refused and keeps the edit', async () => {
    await open(null);
    type('Reyes');
    findButton(root, 'Save')!.click();
    (await pendingRequest(http, '/api/admin/system')).flush(
      { code: 'invalid_text', message: 'Text holds at most 60 characters and no NUL character.' },
      { status: 400, statusText: 'Bad Request' },
    );
    harness.detectChanges();
    expect(root.querySelector('[hlmAlert]')?.textContent).toContain('Text holds at most 60 characters');
    expect(field().value).toBe('Reyes');
    expect(TestBed.inject(Site).name()).toBe('Kapwa');
  });

  it('keeps what was typed while a save was being sent', async () => {
    await open(null);
    type('Reyes');
    findButton(root, 'Save')!.click();
    const put = await pendingRequest(http, '/api/admin/system');
    type('Reyes and Cruz');
    put.flush(null, noContent);
    harness.detectChanges();

    expect(field().value).toBe('Reyes and Cruz');
    expect(root.textContent).toContain('Unsaved changes');
    expect(TestBed.inject(Site).name()).toBe('Reyes');
    findButton(root, 'Discard')!.click();
    harness.detectChanges();
    expect(field().value).toBe('Reyes');
  });

  it('leaves a space typed while a save was being sent, for the words to follow', async () => {
    await open(null);
    type('Reyes');
    findButton(root, 'Save')!.click();
    const put = await pendingRequest(http, '/api/admin/system');
    type('Reyes ');
    put.flush(null, noContent);
    harness.detectChanges();

    expect(field().value).toBe('Reyes ');
    expect(root.textContent).toContain('Saved');
  });

  it('shows the name saved after Discard was pressed while the save was being sent', async () => {
    await open('Cruz');
    type('Reyes');
    findButton(root, 'Save')!.click();
    const put = await pendingRequest(http, '/api/admin/system');
    findButton(root, 'Discard')!.click();
    harness.detectChanges();
    put.flush(null, noContent);
    harness.detectChanges();

    expect(field().value).toBe('Reyes');
    expect(root.textContent).toContain('Saved');
    expect(root.textContent).not.toContain('Unsaved changes');
  });

  it('warns before navigating away with unsaved changes', async () => {
    await open(null);
    type('Reyes');

    const router = TestBed.inject(Router);
    const blocked = router.navigateByUrl('/admin/access');
    await dialogDrawn(confirmDialog);
    findButton(document.body.querySelector(confirmDialog)!, 'Cancel')!.click();
    TestBed.tick();
    await vi.waitFor(() => expect(document.body.querySelector(confirmDialog)).toBeNull());
    expect(await blocked).toBe(false);
    expect(router.url).toBe('/admin/system');
  });

  it('loads the settings when Try again is pressed after a failure', async () => {
    const navigation = harness.navigateByUrl('/admin/system');
    (await pendingRequest(http, '/api/auth/me')).flush({ userId: 'u1', userName: 'owner', role: 'admin' });
    (await pendingRequest(http, '/api/admin/system')).flush(null, { status: 500, statusText: 'Server Error' });
    await navigation;
    harness.detectChanges();
    root = harness.routeNativeElement as HTMLElement;
    expect(root.querySelector('h1')?.textContent).toBe('System');
    expect(root.querySelector('[role="alert"]')?.textContent).toContain('Could not load the settings.');

    findButton(root, 'Try again')!.click();
    harness.detectChanges();
    expect(root.querySelector('[role="alert"]')).toBeNull();

    (await pendingRequest(http, '/api/admin/system')).flush({ siteName: 'Reyes', defaultSiteName: 'Kapwa', siteNameMax: 60, maps: noMaps });
    harness.detectChanges();
    expect(field().value).toBe('Reyes');
    expect(findButton(root, 'Save')!.disabled).toBe(true);
  });

  it('enables maps with OpenFreeMap preset and updates Site signal', async () => {
    await open('Reyes');
    expect(mapsSwitch().getAttribute('aria-checked')).toBe('false');
    expect(findButton(mapsForm(), 'Save')!.disabled).toBe(true);
    // What visitors' browsers send is said before anything is turned on.
    expect(mapsForm().textContent).toContain('tiles.openfreemap.org');

    findButton(mapsForm(), 'Use OpenFreeMap')!.click();
    harness.detectChanges();
    expect(mapsSwitch().getAttribute('aria-checked')).toBe('true');
    expect(styleField('light').value).toBe(openFreeMap.openFreeMapLightStyleUrl);
    expect(styleField('dark').value).toBe(openFreeMap.openFreeMapDarkStyleUrl);
    expect(TestBed.inject(Site).maps().enabled).toBe(false);

    findButton(mapsForm(), 'Save')!.click();
    const put = await pendingRequest(http, '/api/admin/system/maps');
    const styles = { lightStyleUrl: openFreeMap.openFreeMapLightStyleUrl, darkStyleUrl: openFreeMap.openFreeMapDarkStyleUrl };
    expect(put.request.method).toBe('PUT');
    expect(put.request.body).toEqual({ enabled: true, ...styles });
    put.flush({ enabled: true, ...styles });
    harness.detectChanges();

    expect(mapsForm().textContent).toContain('Saved');
    expect(TestBed.inject(Site).maps()).toEqual({ enabled: true, ...styles });
    // The site name is saved apart.
    expect(field().value).toBe('Reyes');
    http.expectNone('/api/admin/system');
  });

  it('asks for a light style before maps can be turned on, and shows it in the dark theme when there is no dark one', async () => {
    await open(null);
    mapsSwitch().click();
    harness.detectChanges();
    expect(mapsForm().querySelector('[role="alert"]')?.textContent).toContain('Enter a light style URL');
    expect(findButton(mapsForm(), 'Save')!.disabled).toBe(true);

    typeStyle('light', ' /styles/local.json ');
    expect(mapsForm().querySelector('[role="alert"]')).toBeNull();
    findButton(mapsForm(), 'Save')!.click();
    const put = await pendingRequest(http, '/api/admin/system/maps');
    expect(put.request.body).toEqual({ enabled: true, lightStyleUrl: '/styles/local.json', darkStyleUrl: null });
    // The server says what pages show from now on, the light style standing in for the dark one.
    put.flush({ enabled: true, lightStyleUrl: '/styles/local.json', darkStyleUrl: '/styles/local.json' });
    harness.detectChanges();

    expect(styleField('light').value).toBe('/styles/local.json');
    expect(TestBed.inject(Site).maps()).toEqual({
      enabled: true,
      lightStyleUrl: '/styles/local.json',
      darkStyleUrl: '/styles/local.json',
    });
  });

  it('gives pages no styles once maps are turned off, and keeps them in the form', async () => {
    await open(null, { ...noMaps, enabled: true, lightStyleUrl: '/styles/light.json' });
    mapsSwitch().click();
    harness.detectChanges();
    findButton(mapsForm(), 'Save')!.click();
    const put = await pendingRequest(http, '/api/admin/system/maps');
    expect(put.request.body).toEqual({ enabled: false, lightStyleUrl: '/styles/light.json', darkStyleUrl: null });
    put.flush({ enabled: false, lightStyleUrl: null, darkStyleUrl: null });
    harness.detectChanges();

    expect(styleField('light').value).toBe('/styles/light.json');
    expect(TestBed.inject(Site).maps()).toEqual({ enabled: false, lightStyleUrl: null, darkStyleUrl: null });
  });

  it('shows why the maps were refused, and Discard brings back what was saved without touching the site name', async () => {
    await open(null, { ...noMaps, enabled: true, lightStyleUrl: '/styles/light.json' });
    type('Reyes');
    typeStyle('light', 'maps.example/light.json');
    findButton(mapsForm(), 'Save')!.click();
    (await pendingRequest(http, '/api/admin/system/maps')).flush(
      { code: 'invalid_value', message: 'A map style URL must start with https://.' },
      { status: 400, statusText: 'Bad Request' },
    );
    harness.detectChanges();
    expect(mapsForm().querySelector('[hlmAlert]')?.textContent).toContain('must start with https://');
    expect(styleField('light').value).toBe('maps.example/light.json');

    findButton(mapsForm(), 'Discard')!.click();
    harness.detectChanges();
    expect(styleField('light').value).toBe('/styles/light.json');
    expect(mapsForm().querySelector('[hlmAlert]')).toBeNull();
    expect(field().value).toBe('Reyes');
  });

  it('warns before navigating away with unsaved maps', async () => {
    await open(null);
    typeStyle('light', '/styles/light.json');

    const blocked = TestBed.inject(Router).navigateByUrl('/admin/access');
    await dialogDrawn(confirmDialog);
    findButton(document.body.querySelector(confirmDialog)!, 'Cancel')!.click();
    expect(await blocked).toBe(false);
  });

  function stylesShown(): boolean {
    return mapsForm().querySelector('hlm-collapsible-content')!.getAttribute('data-state') === 'open';
  }

  it('keeps the style URLs folded away until they are asked for', async () => {
    await open(null, { ...noMaps, enabled: true, lightStyleUrl: openFreeMap.openFreeMapLightStyleUrl });
    expect(stylesShown()).toBe(false);
    findButton(mapsForm(), 'Custom styles')!.click();
    harness.detectChanges();
    expect(stylesShown()).toBe(true);
  });

  it('shows the style URLs from the start when an admin set their own', async () => {
    await open(null, { ...noMaps, enabled: true, lightStyleUrl: '/styles/light.json' });
    expect(stylesShown()).toBe(true);
  });

  it('opens the style URLs when maps are turned on without one', async () => {
    await open(null);
    expect(stylesShown()).toBe(false);
    mapsSwitch().click();
    harness.detectChanges();
    expect(stylesShown()).toBe(true);
  });

  it('stages the defaults on Reset to defaults, which shows only while the maps differ from them', async () => {
    await open(null, { ...noMaps, enabled: true, lightStyleUrl: '/styles/light.json' });
    findButton(mapsForm(), 'Reset to defaults')!.click();
    harness.detectChanges();
    expect(mapsSwitch().getAttribute('aria-checked')).toBe('false');
    expect(styleField('light').value).toBe('');
    expect(mapsForm().textContent).toContain('Unsaved changes');
    expect(findButton(mapsForm(), 'Reset to defaults')).toBeUndefined();
    http.expectNone('/api/admin/system/maps');
  });
});
