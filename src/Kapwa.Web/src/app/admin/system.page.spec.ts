import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Router, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { expect, vi } from 'vitest';
import { routes } from '../app.routes';
import { Site } from '../core/site';
import { confirmDialog, dialogDrawn, findButton, hostConfirmations, noContent } from '../testing/dialog';
import { pendingRequest } from '../testing/http';

describe('SystemPage', () => {
  let http: HttpTestingController;
  let harness: RouterTestingHarness;
  let root: HTMLElement;

  async function open(siteName: string | null): Promise<void> {
    const navigation = harness.navigateByUrl('/admin/system');
    (await pendingRequest(http, '/api/auth/me')).flush({ userId: 'u1', userName: 'owner', role: 'admin' });
    (await pendingRequest(http, '/api/admin/system')).flush({ siteName, defaultSiteName: 'Kapwa', siteNameMax: 60 });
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

    (await pendingRequest(http, '/api/admin/system')).flush({ siteName: 'Reyes', defaultSiteName: 'Kapwa', siteNameMax: 60 });
    harness.detectChanges();
    expect(field().value).toBe('Reyes');
    expect(findButton(root, 'Save')!.disabled).toBe(true);
  });
});
