import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { expect, vi } from 'vitest';
import { routes } from '../app.routes';
import { Toasts } from '../core/toasts';
import {
  clearOverlays,
  confirmDialog,
  dialogDrawn,
  dialogGone,
  findButton,
  hostConfirmations,
  menuItem,
  noContent,
  typeInto,
} from '../testing/dialog';
import { pendingRequest } from '../testing/http';

const url = '/api/admin/shared-passwords';
const editor = 'app-shared-password-dialog';
const settings = {
  publicAccess: false,
  public: { level: 'masked', sourceFiles: false, memos: false },
  guests: { level: 'masked', sourceFiles: true, memos: false },
  recentDeathYears: null,
  infersDeaths: false,
  inferredDeaths: 0,
};
const friends = { id: 'p1', name: 'Archive friends', role: 'viewer', password: 'maple river lantern otter' };
const cousins = { id: 'p2', name: 'Cousins', role: 'guest', password: 'cedar kettle window pebble' };

describe('Shared passwords', () => {
  let http: HttpTestingController;
  let harness: RouterTestingHarness;
  let root: HTMLElement;

  async function open(entries: object[] = [friends, cousins]): Promise<void> {
    const navigation = harness.navigateByUrl('/admin/access');
    (await pendingRequest(http, '/api/auth/me')).flush({ userId: 'u1', userName: 'owner', role: 'admin' });
    (await pendingRequest(http, '/api/admin/access')).flush(settings);
    await navigation;
    harness.detectChanges();
    root = harness.routeNativeElement as HTMLElement;
    await list(entries);
  }

  /** Answers the request for the list. */
  async function list(entries: object[]): Promise<void> {
    const request = await pendingRequest(http, url);
    expect(request.request.method).toBe('GET');
    request.flush(entries);
    harness.detectChanges();
  }

  function rows(): HTMLElement[] {
    return Array.from(root.querySelectorAll<HTMLElement>('app-shared-passwords li'));
  }

  function press(scope: ParentNode, text: string): void {
    findButton(scope, text)!.click();
    harness.detectChanges();
  }

  function dialog(): HTMLElement {
    return document.body.querySelector<HTMLElement>(editor)!;
  }

  function passwordBox(): HTMLInputElement {
    return dialog().querySelector<HTMLInputElement>('#shared-password-password')!;
  }

  function selectedRole(): string | undefined {
    return dialog().querySelector('hlm-toggle-group button[data-state="on"]')?.textContent?.trim();
  }

  async function openAdd(): Promise<void> {
    press(root, 'Add password');
    await dialogDrawn(editor);
  }

  async function openEdit(row: number): Promise<void> {
    menuItem(rows()[row], 'Edit')!.click();
    await dialogDrawn(editor);
  }

  /** Presses the dialog's button and waits for the question it asks, which it gives. */
  async function asked(button: string): Promise<HTMLElement> {
    press(dialog(), button);
    await dialogDrawn(confirmDialog);
    return document.body.querySelector<HTMLElement>(confirmDialog)!;
  }

  /** Answers the question with the button, and waits for it to be gone. */
  async function answer(question: HTMLElement, button: string): Promise<void> {
    findButton(question, button)!.click();
    await vi.waitFor(() => {
      TestBed.tick();
      expect(document.body.querySelector(confirmDialog)).toBeNull();
    });
  }

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter(routes)],
    }).compileComponents();
    hostConfirmations();
    http = TestBed.inject(HttpTestingController);
    harness = await RouterTestingHarness.create();
  });

  afterEach(() => {
    delete (navigator as { clipboard?: unknown }).clipboard;
    clearOverlays();
  });

  it('lists each password hidden until it is shown, and copies it', async () => {
    const toasts = TestBed.inject(Toasts);
    const copied = vi.spyOn(toasts, 'success').mockImplementation(() => undefined);
    const failed = vi.spyOn(toasts, 'error').mockImplementation(() => undefined);
    await open();

    expect(rows().length).toBe(2);
    expect(rows()[0].textContent).toContain('Archive friends');
    expect(rows()[0].textContent).toContain('Viewer');
    expect(rows()[1].textContent).toContain('Cousins');
    expect(rows()[1].textContent).toContain('Guest');
    expect(root.textContent).not.toContain(friends.password);
    expect(root.textContent).not.toContain(cousins.password);

    press(rows()[1], 'Show');
    expect(rows()[1].textContent).toContain(cousins.password);
    expect(root.textContent).not.toContain(friends.password);
    press(rows()[1], 'Hide');
    expect(root.textContent).not.toContain(cousins.password);

    const writeText = vi.fn().mockResolvedValue(undefined);
    Object.defineProperty(navigator, 'clipboard', { value: { writeText }, configurable: true });
    press(rows()[1], 'Copy');
    expect(writeText).toHaveBeenCalledExactlyOnceWith(cousins.password);
    await vi.waitFor(() => expect(copied).toHaveBeenCalledExactlyOnceWith('Password copied'));

    delete (navigator as { clipboard?: unknown }).clipboard;
    press(rows()[0], 'Copy');
    await vi.waitFor(() =>
      expect(failed).toHaveBeenCalledExactlyOnceWith('Could not copy the password', 'Show it and copy it by hand.'),
    );
  });

  it('adds a password with a suggestion, as a guest unless Viewer is confirmed', async () => {
    await open([]);
    expect(root.textContent).toContain('No shared passwords yet.');

    await openAdd();
    const first = passwordBox().value;
    expect(first).toMatch(/^[a-z]+( [a-z]+){4}$/);
    expect(selectedRole()).toBe('Guest');
    expect(dialog().textContent).not.toContain('signs out everyone');
    press(dialog(), 'Suggest');
    expect(passwordBox().value).not.toBe(first);
    expect(passwordBox().value).toMatch(/^[a-z]+( [a-z]+){4}$/);

    typeInto('#shared-password-password', ' elevenchars ');
    press(dialog(), 'Add');
    expect(dialog().textContent).toContain('Enter a name.');
    expect(dialog().textContent).toContain('Use at least 12 characters.');
    http.expectNone(url);

    typeInto('#shared-password-name', 'Cousins');
    typeInto('#shared-password-password', cousins.password);
    press(dialog(), 'Viewer');
    let question = await asked('Add');
    expect(question.textContent).toContain('Let this password read everything?');
    expect(question.textContent).toContain(
      'Anyone with it will read private records, issues and living people in full, whatever the settings on this page are.',
    );
    await answer(question, 'Cancel');
    http.expectNone(url);

    question = await asked('Add');
    await answer(question, 'Add');
    const post = await pendingRequest(http, url);
    expect(post.request.method).toBe('POST');
    expect(post.request.body).toEqual({ name: 'Cousins', password: cousins.password, role: 'viewer' });
    post.flush({ id: 'p2' });
    await dialogGone(editor);
    await list([{ ...cousins, role: 'viewer' }]);
    expect(rows().length).toBe(1);
  });

  it('edits without asking when the role stays, asks when a guest becomes a viewer, and deletes after asking', async () => {
    await open();

    await openEdit(0);
    expect(dialog().textContent).toContain('Changing it signs out everyone who used the old one.');
    expect(passwordBox().value).toBe(friends.password);
    typeInto('#shared-password-name', 'Archivists');
    press(dialog(), 'Save');
    expect(document.body.querySelector(confirmDialog)).toBeNull();
    let put = await pendingRequest(http, `${url}/p1`);
    expect(put.request.method).toBe('PUT');
    expect(put.request.body).toEqual({ name: 'Archivists', password: friends.password, role: 'viewer' });
    put.flush(null, noContent);
    await dialogGone(editor);
    await list([{ ...friends, name: 'Archivists' }, cousins]);

    await openEdit(1);
    expect(selectedRole()).toBe('Guest');
    press(dialog(), 'Suggest');
    const suggested = passwordBox().value;
    expect(suggested).not.toBe(cousins.password);
    press(dialog(), 'Viewer');
    let question = await asked('Save');
    await answer(question, 'Cancel');
    http.expectNone(`${url}/p2`);
    question = await asked('Save');
    await answer(question, 'Save');
    put = await pendingRequest(http, `${url}/p2`);
    expect(put.request.body).toEqual({ name: 'Cousins', password: suggested, role: 'viewer' });
    put.flush(null, noContent);
    await dialogGone(editor);
    await list([friends, { ...cousins, role: 'viewer', password: suggested }]);

    menuItem(rows()[1], 'Delete')!.click();
    await dialogDrawn(confirmDialog);
    question = document.body.querySelector<HTMLElement>(confirmDialog)!;
    expect(question.textContent).toContain('Delete Cousins?');
    expect(question.textContent).toContain('Everyone who signed in with it is signed out, and the password stops working.');
    http.expectNone(`${url}/p2`);
    await answer(question, 'Delete');
    const removal = await pendingRequest(http, `${url}/p2`);
    expect(removal.request.method).toBe('DELETE');
    removal.flush(null, noContent);
    await list([friends]);
    expect(rows().length).toBe(1);
  });

  it('keeps unsaved Living people edits when a password is added', async () => {
    await open([]);
    root.querySelector<HTMLElement>('#public-source-files')!.click();
    harness.detectChanges();
    expect(root.textContent).toContain('Unsaved changes');

    await openAdd();
    typeInto('#shared-password-name', 'Cousins');
    press(dialog(), 'Add');
    (await pendingRequest(http, url)).flush({ id: 'p2' });
    await dialogGone(editor);
    await list([cousins]);

    expect(rows().length).toBe(1);
    expect(root.textContent).toContain('Unsaved changes');
    expect(root.querySelector('#public-source-files')!.getAttribute('aria-checked')).toBe('true');
    http.expectNone('/api/admin/access');
  });
});
