import '../testing/layout';
import { CdkDrag, CdkDropList } from '@angular/cdk/drag-drop';
import { TestBed } from '@angular/core/testing';
import { By } from '@angular/platform-browser';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Router, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { vi } from 'vitest';
import { routes } from '../app.routes';
import { OpenFailures } from '../core/open-failures';
import { SessionUser } from '../core/session.service';
import { clearOverlays, confirmDialog, dialogDrawn, findButton, hostConfirmations, noContent, textOf } from '../testing/dialog';
import { answerEmptyCheck, cardTitles, noFamily, onThisDay } from '../testing/home';
import { openRequest, pendingRequest } from '../testing/http';
import { answerNoSession } from '../testing/session';
import { LOAD_LAYOUT_EDITOR } from './layout-draft';
import { StoredLayout } from './widgets';

const related = 'How are two people related?';

/** A layout of the reader's own, which no template is the same as. */
const three: StoredLayout = {
  template: null,
  widgets: [
    { key: 'how-related', width: 1 },
    { key: 'surnames', width: 1 },
    { key: 'recent-people', width: 2 },
  ],
};

describe('Customize', () => {
  let http: HttpTestingController;
  let harness: RouterTestingHarness;

  beforeEach(() => {
    localStorage.clear();
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter(routes)],
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    vi.restoreAllMocks();
    clearOverlays();
    localStorage.clear();
  });

  const page = () => harness.routeNativeElement as HTMLElement;
  const button = (name: string) => page().querySelector<HTMLButtonElement>(`button[aria-label="${name}"]`)!;
  const layoutUrl = '/api/preferences/home';

  async function draw(): Promise<void> {
    await harness.fixture.whenStable();
    harness.detectChanges();
  }

  async function press(control: HTMLElement): Promise<void> {
    control.focus();
    control.click();
    await draw();
  }

  const focused = () => document.activeElement?.getAttribute('aria-label') ?? (document.activeElement && textOf(document.activeElement));

  /** Opens the home page as the user, whose account keeps the layout given. */
  async function open(user: Partial<SessionUser> = {}, stored: StoredLayout = three): Promise<void> {
    harness = await RouterTestingHarness.create();
    document.body.append(harness.fixture.nativeElement);
    const navigation = harness.navigateByUrl('/');
    (await pendingRequest(http, '/api/auth/me')).flush({ userId: 'u1', userName: 'ana', role: 'viewer', sourceFiles: true, memos: true, ...user });
    await navigation;
    await answerEmptyCheck(http);
    if (user.userId !== null) {
      (await openRequest(http, layoutUrl)).flush(stored);
    }
    await draw();
  }

  async function customize(): Promise<void> {
    findButton(page(), 'Customize')!.click();
    await vi.waitFor(async () => {
      await draw();
      expect(findButton(page(), 'Done')).toBeDefined();
    });
  }

  /** The layout Done sends, answered with the status given. */
  async function done(refused?: string): Promise<unknown> {
    findButton(page(), 'Done')!.click();
    const put = await openRequest(http, (r) => r.method === 'PUT' && r.url === layoutUrl);
    if (refused) {
      put.flush({ code: 'invalid_value', message: refused }, { status: 400, statusText: 'Bad Request' });
    } else {
      put.flush(null, noContent);
    }
    await draw();
    return put.request.body;
  }

  it('arranges the widgets and saves what Done was pressed on', async () => {
    await open();
    expect(cardTitles(page())).toEqual([related, 'Surnames', 'Recent people']);
    await customize();
    expect(findButton(page(), 'Customize')).toBeUndefined();
    await press(button('Move Recent people earlier'));
    await press(button('Change width of Surnames'));
    await press(button('Remove How are we related?'));
    await press(button('Add Recent citations'));
    expect(cardTitles(page())).toEqual(['Recent people', 'Surnames', 'Recent citations']);

    const arranged = {
      template: null,
      widgets: [
        { key: 'recent-people', width: 2 },
        { key: 'surnames', width: 2 },
        { key: 'recent-citations', width: 1 },
      ],
    };
    expect(await done()).toEqual(arranged);
    expect(findButton(page(), 'Done')).toBeUndefined();
    expect(cardTitles(page())).toEqual(['Recent people', 'Surnames', 'Recent citations']);
    expect(focused()).toBe('Customize');

    await customize();
    await press(button('Move Recent people later'));
    expect(cardTitles(page())).toEqual(['Surnames', 'Recent people', 'Recent citations']);
    findButton(page(), 'Cancel')!.click();
    await draw();
    expect(cardTitles(page())).toEqual(['Recent people', 'Surnames', 'Recent citations']);
    http.expectNone(layoutUrl);

    await customize();
    await press(findButton(page(), 'Research')!);
    expect(cardTitles(page())).toEqual(['Continue', 'Loose ends', 'Latest changes', 'Open memos', 'Pinned', onThisDay()]);
    expect(await done('That layout is not one.')).toEqual({ template: 'research', widgets: null });
    expect(textOf(page().querySelector('[role="alert"]')!)).toBe('That layout is not one.');
    expect(cardTitles(page())).toEqual(['Continue', 'Loose ends', 'Latest changes', 'Open memos', 'Pinned', onThisDay()]);
    expect(await done()).toEqual({ template: 'research', widgets: null });
    expect(page().querySelector('[role="alert"]')).toBeNull();
    expect(cardTitles(page())).toEqual(['Continue', 'Loose ends', 'Latest changes', 'Open memos', 'Pinned', onThisDay()]);
  });

  it('says each change and keeps the keyboard where it was', async () => {
    await open();
    await customize();
    const said = () => textOf(page().querySelector('[aria-live="polite"].layout-change')!);
    expect(focused()).toBe('Cancel');

    await press(button('Move Surnames earlier'));
    expect(said()).toBe('Surnames moved to 1 of 3.');
    expect(focused()).toBe('Move Surnames earlier');
    await press(button('Move Surnames earlier'));
    expect(cardTitles(page())).toEqual(['Surnames', related, 'Recent people']);
    expect(focused()).toBe('Move Surnames earlier');

    for (const width of ['2 columns', '3 columns', '1 column']) {
      await press(button('Change width of Surnames'));
      expect(said()).toBe(`Surnames is ${width} wide.`);
    }
    expect(focused()).toBe('Change width of Surnames');

    await press(button('Remove Surnames'));
    expect(said()).toBe('Surnames removed.');
    expect(focused()).toBe('Remove How are we related?');
    await press(button('Remove Recent people'));
    expect(focused()).toMatch(/^Add /);

    const additions = () => Array.from(page().querySelectorAll<HTMLButtonElement>('button[aria-label^="Add "]'));
    expect(additions().map((b) => b.getAttribute('aria-label'))).toEqual([
      'Add Continue',
      'Add Loose ends',
      'Add Latest changes',
      'Add Open memos',
      'Add Pinned',
      'Add On this day',
      'Add Your family',
      'Add Someone to meet',
      'Add Surnames',
      'Add Recent citations',
      'Add Recent people',
    ]);
    await press(button('Add Surnames'));
    expect(said()).toBe('Surnames added as 2 of 2.');
    expect(focused()).toBe('Add Recent citations');
    while (additions().length > 0) {
      await press(additions()[0]);
    }
    expect(textOf(page())).toContain('Every widget is on your home page.');
    expect(page().contains(document.activeElement)).toBe(true);
  });

  it('says that a home page without widgets has none, and how to add some', async () => {
    const none = 'There are no widgets on your home page. Choose Customize to add some.';
    await open({}, { template: null, widgets: [{ key: 'surnames', width: 1 }] });
    expect(textOf(page())).not.toContain(none);
    await customize();
    await press(button('Remove Surnames'));
    expect(textOf(page())).not.toContain(none);
    await done();
    expect(textOf(page())).toContain(none);
  });

  it('says so when none of the widgets has anything to show', async () => {
    const line = 'Your widgets have nothing to show yet. Choose Customize to add others.';
    const family = async () => {
      (await openRequest(http, '/api/home/family')).flush(noFamily);
      await draw();
    };
    await open({}, { template: null, widgets: [{ key: 'family', width: 3 }] });
    expect(textOf(page())).not.toContain(line);
    await family();
    expect(cardTitles(page())).toEqual([]);
    expect(textOf(page())).toContain(line);

    await customize();
    await family();
    expect(textOf(page())).not.toContain(line);
    await press(button('Add Surnames'));
    await done();
    await family();
    expect(cardTitles(page())).toEqual(['Surnames']);
    expect(textOf(page())).not.toContain(line);
  });

  it('says nothing of missing widgets before the layout is read', async () => {
    harness = await RouterTestingHarness.create();
    const navigation = harness.navigateByUrl('/');
    (await pendingRequest(http, '/api/auth/me')).flush({ userId: 'u1', userName: 'ana', role: 'guest' });
    await navigation;
    await answerEmptyCheck(http);
    harness.detectChanges();
    const kept = await openRequest(http, layoutUrl);
    expect(textOf(page())).not.toContain('There are no widgets');
    // A layout can also hold nothing but widgets the reader is not offered.
    kept.flush({ template: null, widgets: [{ key: 'loose-ends', width: 1 }] });
    await draw();
    expect(textOf(page())).toContain('There are no widgets on your home page.');
  });

  it('passes over a widget the reader is not offered and keeps it where it is', async () => {
    const widgets = [
      { key: 'surnames', width: 1 },
      { key: 'loose-ends', width: 1 },
      { key: 'recent-people', width: 2 },
    ];
    await open({ role: 'guest' }, { template: null, widgets });
    expect(cardTitles(page())).toEqual(['Surnames', 'Recent people']);
    await customize();
    expect(button('Add Loose ends')).toBeNull();
    await press(button('Move Recent people earlier'));
    expect(cardTitles(page())).toEqual(['Recent people', 'Surnames']);
    expect(await done()).toEqual({ template: null, widgets: [widgets[2], widgets[1], widgets[0]] });
  });

  it('puts a dragged widget where it was dropped', async () => {
    const widgets = [
      { key: 'surnames', width: 1 },
      { key: 'loose-ends', width: 1 },
      { key: 'recent-people', width: 2 },
      { key: 'recent-citations', width: 1 },
    ];
    await open({ role: 'guest' }, { template: null, widgets });
    await customize();
    const grid = harness.fixture.debugElement.query(By.directive(CdkDropList));
    expect(grid.queryAll(By.directive(CdkDrag)).map((item) => item.nativeElement.parentElement)).toEqual(Array(3).fill(grid.nativeElement));
    const drop = async (previousIndex: number, currentIndex: number) => {
      grid.triggerEventHandler('cdkDropListDropped', { previousIndex, currentIndex });
      await draw();
    };

    await drop(0, 2);
    expect(cardTitles(page())).toEqual(['Recent people', 'Recent citations', 'Surnames']);
    await drop(1, 1);
    expect(textOf(page().querySelector('.layout-change')!)).toBe('Surnames moved to 3 of 3.');
    expect(await done()).toEqual({ template: null, widgets: [widgets[1], widgets[2], widgets[3], widgets[0]] });
  });

  it('asks before the page is left with a change', async () => {
    await open();
    hostConfirmations();
    await customize();
    const router = TestBed.inject(Router);
    const unload = () => {
      const event = new Event('beforeunload', { cancelable: true });
      window.dispatchEvent(event);
      return event.defaultPrevented;
    };
    expect(unload()).toBe(false);
    await press(button('Move Surnames earlier'));
    expect(unload()).toBe(true);

    const leaving = router.navigateByUrl('/persons');
    await dialogDrawn(confirmDialog);
    const question = document.body.querySelector(confirmDialog)!;
    expect(question.textContent).toContain('Leave without saving?');
    findButton(question, 'Cancel')!.click();
    expect(await leaving).toBe(false);
    expect(router.url).toBe('/');

    await press(button('Move Surnames later'));
    expect(unload()).toBe(false);
  });

  it('keeps the layout of a shared password in the browser', async () => {
    await open({ userId: null, userName: null, sharedPassword: true });
    await customize();
    await press(button('Remove Surnames'));
    findButton(page(), 'Done')!.click();
    await draw();
    expect(findButton(page(), 'Customize')).toBeDefined();
    expect(cardTitles(page())).toEqual(['Your family', 'Someone to meet', onThisDay(), related, 'Recent people']);
    expect(localStorage.getItem('kapwa.home')).toContain('recent-people');
    http.expectNone(layoutUrl);
  });

  it('is not offered to someone with no session, who gets the Family template', async () => {
    harness = await RouterTestingHarness.create();
    const navigation = harness.navigateByUrl('/');
    await answerNoSession(http, { publicAccess: true });
    await navigation;
    await answerEmptyCheck(http);
    await draw();
    expect(cardTitles(page())).toEqual(['Your family', 'Someone to meet', onThisDay(), related, 'Surnames', 'Recent people']);
    expect(findButton(page(), 'Customize')).toBeUndefined();
    http.expectNone(layoutUrl);
  });

  it('is not offered while the kept layout could not be read, so that nothing is saved over it', async () => {
    harness = await RouterTestingHarness.create();
    const navigation = harness.navigateByUrl('/');
    (await pendingRequest(http, '/api/auth/me')).flush({ userId: 'u1', userName: 'ana', role: 'viewer' });
    await navigation;
    await answerEmptyCheck(http);
    (await openRequest(http, layoutUrl)).flush(null, { status: 500, statusText: 'Server Error' });
    await draw();
    expect(cardTitles(page())).toEqual(['Your family', 'Someone to meet', onThisDay(), related, 'Surnames', 'Recent people']);
    expect(findButton(page(), 'Customize')).toBeUndefined();
  });

  it('takes no other template while the layout is being saved', async () => {
    await open();
    await customize();
    await press(button('Remove Surnames'));
    findButton(page(), 'Done')!.click();
    const put = await openRequest(http, (r) => r.method === 'PUT' && r.url === layoutUrl);
    await press(findButton(page(), 'Research')!);
    expect(cardTitles(page())).toEqual([related, 'Recent people']);
    put.flush(null, noContent);
    await draw();
    expect(cardTitles(page())).toEqual([related, 'Recent people']);
  });

  it('says so when its code could not be loaded', async () => {
    TestBed.resetTestingModule();
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter(routes),
        { provide: LOAD_LAYOUT_EDITOR, useValue: () => Promise.reject(new Error('gone')) },
      ],
    });
    http = TestBed.inject(HttpTestingController);
    const told = vi.spyOn(TestBed.inject(OpenFailures), 'tell').mockResolvedValue();
    await open();
    findButton(page(), 'Customize')!.click();
    await vi.waitFor(() => expect(told).toHaveBeenCalledExactlyOnceWith('layout editor'));
    expect(cardTitles(page())).toEqual([related, 'Surnames', 'Recent people']);
  });
});
