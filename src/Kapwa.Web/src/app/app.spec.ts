import './testing/layout';
import { MockPlatformLocation } from '@angular/common/testing';
import { Location, PlatformLocation } from '@angular/common';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Title } from '@angular/platform-browser';
import { provideRouter, Router, withRouterConfig } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { App } from './app';
import { routes } from './app.routes';
import { AppUpdate } from './core/app-update';
import { BrowserLocation } from './core/browser-location';
import { IssueUpdates } from './core/issue-updates';
import { Keyboard } from './core/keyboard';
import { dialogDefaults, routerOptions } from './core/leaving';
import { AccessView } from './core/models';
import { PageNames } from './core/page-names';
import { SessionService } from './core/session.service';
import { Site } from './core/site';
import { Toasts } from './core/toasts';
import { OpenEdits } from './edit/dialog-changes';
import { NewRecords } from './edit/new-records';
import { answerDiscardQuestion, cancelDialog, clearOverlays, confirmDialog, dialogDrawn, dialogGone, findButton, typeInto } from './testing/dialog';
import { openRequest, pendingRequest } from './testing/http';
import { FakeLiveHub, provideFakeLiveHub } from './testing/live-hub';
import { answerNoSession } from './testing/session';

describe('App', () => {
  let http: HttpTestingController;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [App],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideFakeLiveHub(),
        provideRouter(routes, withRouterConfig(routerOptions)),
        dialogDefaults,
        // A history that Back can move in.
        { provide: PlatformLocation, useClass: MockPlatformLocation },
      ],
    }).compileComponents();
    http = TestBed.inject(HttpTestingController);
  });

  /** Lets the page settle, and draws it. */
  async function settled(fixture: ComponentFixture<App>): Promise<void> {
    await fixture.whenStable();
    fixture.detectChanges();
  }

  /** Answers the session check, which only the first navigation makes, for a user of `role`, then lets the page settle. */
  async function signedIn(navigation: Promise<unknown>, fixture: ComponentFixture<App>, role = 'editor'): Promise<void> {
    if (!TestBed.inject(SessionService).remembered) {
      (await pendingRequest(http, '/api/auth/me')).flush({ userId: 'u1', userName: 'owner', role });
    }
    await navigation;
    await settled(fixture);
  }

  /** Answers the session check of a navigation for someone with no session, then lets the page settle. */
  async function withoutSession(navigation: Promise<unknown>, fixture: ComponentFixture<App>, access: Partial<AccessView>): Promise<void> {
    await answerNoSession(http, access);
    await navigation;
    await settled(fixture);
  }

  async function openTree(url: string, fixture: ComponentFixture<App>): Promise<HTMLElement> {
    const harness = await RouterTestingHarness.create();
    await signedIn(harness.navigateByUrl(url), fixture);
    return fixture.nativeElement as HTMLElement;
  }

  it('shows the Kapwa heading', async () => {
    const fixture = TestBed.createComponent(App);
    await fixture.whenStable();
    const compiled = fixture.nativeElement as HTMLElement;
    expect(compiled.querySelector('h1')?.textContent?.trim()).toBe('Kapwa');
  });

  it('shows who is signed in', async () => {
    const fixture = TestBed.createComponent(App);
    const harness = await RouterTestingHarness.create();
    const navigation = harness.navigateByUrl('/');
    (await pendingRequest(http, '/api/auth/me')).flush({ userId: 'u1', userName: 'owner', role: 'editor' });
    await navigation;
    await fixture.whenStable();
    fixture.detectChanges();
    expect((fixture.nativeElement as HTMLElement).textContent).toContain('owner');
  });

  /** Opens the user's menu in the sidebar's footer, unless it is open, and returns the item called `name`. */
  async function menuItem(root: HTMLElement, fixture: ComponentFixture<App>, name: string): Promise<HTMLElement | undefined> {
    if (!document.body.querySelector('[hlmDropdownMenuItem]')) {
      root.querySelector<HTMLButtonElement>('button[aria-label="Account menu"]')!.click();
      await fixture.whenStable();
      fixture.detectChanges();
    }
    return Array.from(document.body.querySelectorAll<HTMLElement>('[hlmDropdownMenuItem]')).find(
      (item) => item.textContent?.trim() === name,
    );
  }

  it("names the version the API reports in the user's menu, and leaves the line out when it reports none", async () => {
    const fixture = TestBed.createComponent(App);
    const harness = await RouterTestingHarness.create();
    const navigation = harness.navigateByUrl('/');
    (await pendingRequest(http, '/api/auth/me')).flush({ userId: 'u1', userName: 'owner', role: 'editor', version: '0.1.0+abc1234' });
    await navigation;
    await fixture.whenStable();
    fixture.detectChanges();
    await menuItem(fixture.nativeElement as HTMLElement, fixture, 'Theme');
    expect(document.body.querySelector('[data-app-version]')?.textContent?.trim()).toBe('Kapwa 0.1.0+abc1234');

    TestBed.inject(SessionService).user.set({ userId: 'u1', userName: 'owner', role: 'editor' });
    await fixture.whenStable();
    fixture.detectChanges();
    expect(document.body.querySelector('[data-app-version]')).toBeNull();
  });

  it('names someone signed in with a shared password by their role', async () => {
    const fixture = TestBed.createComponent(App);
    const harness = await RouterTestingHarness.create();
    const navigation = harness.navigateByUrl('/');
    (await pendingRequest(http, '/api/auth/me')).flush({ userId: null, userName: null, role: 'viewer', sharedPassword: true });
    await navigation;
    await fixture.whenStable();
    fixture.detectChanges();

    const root = fixture.nativeElement as HTMLElement;
    const account = root.querySelector<HTMLButtonElement>('button[aria-label="Account menu"]')!;
    expect(account.querySelector('[hlmAvatarFallback]')?.textContent?.trim()).toBe('V');
    expect(account.querySelector('.user-name')?.textContent?.trim()).toBe('Viewer');

    expect(await menuItem(root, fixture, 'Preferences')).toBeDefined();
    expect(await menuItem(root, fixture, 'Theme')).toBeDefined();
    expect(await menuItem(root, fixture, 'Sign out')).toBeDefined();
    expect(document.body.querySelector('[hlmDropdownMenuLabel]')?.textContent?.trim()).toBe('Viewer');
  });

  it('offers the preferences in the user menu', async () => {
    const fixture = TestBed.createComponent(App);
    const root = await openTree('/', fixture);
    const item = await menuItem(root, fixture, 'Preferences');
    expect(item).toBeDefined();

    item!.click();
    (await pendingRequest(http, '/api/preferences')).flush({ self: { person: null } });
    await settled(fixture);
    expect(TestBed.inject(Router).url).toBe('/preferences');
  });

  it('shows no list of trees and never asks for one', async () => {
    const fixture = TestBed.createComponent(App);
    const root = await openTree('/', fixture);
    http.expectNone((request) => request.url.endsWith('trees'));
    expect(root.querySelector('nav[aria-label="Trees"]')).toBeNull();
    const home = root.querySelector('hlm-sidebar a[href="/"]');
    expect(home?.textContent?.trim()).toBe('Kapwa');
    const trail = root.querySelector('nav[aria-label="Breadcrumb"]')!;
    expect(trail.querySelectorAll('li').length).toBe(0);
  });

  it('starts the trail of a list page with its sidebar item alone, unlinked', async () => {
    const fixture = TestBed.createComponent(App);
    const root = await openTree('/sources', fixture);
    const trail = root.querySelector('nav[aria-label="Breadcrumb"]')!;
    expect(trail.textContent?.trim()).toBe('Sources');
    expect(trail.querySelector('a')).toBeNull();
    expect(trail.textContent).not.toContain('Kapwa');
  });

  it('leads from a tree back to the person and to People, and says when the person is not found', async () => {
    const fixture = TestBed.createComponent(App);
    const root = await openTree('/persons/p1/tree', fixture);
    (await pendingRequest(http, '/api/persons/p1/pedigree?generations=3')).flush({
      rootPersonId: 'p1',
      slots: [{ number: 1, personId: 'p1', sex: 'male', moreParents: 0, untrusted: { nameAsWritten: 'Antonio Alagon' } }],
    });
    (await pendingRequest(http, '/api/persons/p1/descendants?generations=1')).flush({
      rootPersonId: 'p1',
      root: { person: { personId: 'p1', sex: 'male', untrusted: { nameAsWritten: 'Antonio Alagon' } }, families: [], childrenBeyond: false },
    });
    await fixture.whenStable();
    fixture.detectChanges();

    const trail = root.querySelector('nav[aria-label="Breadcrumb"]')!;
    expect(Array.from(trail.querySelectorAll('a')).map((a) => [a.textContent?.trim(), a.getAttribute('href')])).toEqual([
      ['People', '/persons'],
      ['Antonio Alagon', '/persons/p1'],
    ]);
    expect(trail.textContent).toContain('Tree');

    await signedIn(TestBed.inject(Router).navigateByUrl('/persons/gone'), fixture);
    (await pendingRequest(http, '/api/persons/gone')).flush(
      { code: 'person_not_found', message: 'x' },
      { status: 404, statusText: 'Not Found' },
    );
    await fixture.whenStable();
    fixture.detectChanges();
    expect(trail.querySelector('[hlmSkeleton]')).toBeNull();
    expect(trail.textContent).toContain('Not found');
  });

  it('names a page that shows no record after its linked sidebar item', async () => {
    const fixture = TestBed.createComponent(App);
    const root = await openTree('/citations/new', fixture);
    const trail = root.querySelector('nav[aria-label="Breadcrumb"]')!;
    expect(Array.from(trail.querySelectorAll('a')).map((a) => [a.textContent?.trim(), a.getAttribute('href')])).toEqual([
      ['Citations', '/citations'],
    ]);
    expect(trail.textContent).toContain('New citation');
    expect(trail.querySelector('[hlmBreadcrumbPage]')?.textContent?.trim()).toBe('New citation');
  });

  it('names a source in the trail', async () => {
    const fixture = TestBed.createComponent(App);
    const root = await openTree('/sources/s1', fixture);
    (await pendingRequest(http, '/api/sources/s1')).flush({
      id: 's1',
      version: 1,
      holdings: [],
      files: [],
      untrusted: { title: 'Maribojoc baptisms', notes: null },
      citations: [],
    });
    await fixture.whenStable();
    fixture.detectChanges();
    const trail = root.querySelector('nav[aria-label="Breadcrumb"]')!;
    expect(Array.from(trail.querySelectorAll('a')).map((a) => [a.textContent?.trim(), a.getAttribute('href')])).toEqual([
      ['Sources', '/sources'],
    ]);
    expect(trail.querySelector('[hlmBreadcrumbPage]')?.textContent?.trim()).toBe('Maribojoc baptisms');
  });

  /** The sidebar's items, each with where it leads, in order. */
  const sidebarItems = (root: HTMLElement) =>
    Array.from(root.querySelectorAll('hlm-sidebar [hlmSidebarContent] a')).map((a) => [a.textContent?.trim(), a.getAttribute('href')]);

  it('lists the kinds of record in the sidebar, and nothing that adds one', async () => {
    const fixture = TestBed.createComponent(App);
    const root = await openTree('/', fixture);
    expect(sidebarItems(root)).toEqual([
      ['People', '/persons'],
      ['Places', '/places'],
      ['Memos', '/memos'],
      ['Citations', '/citations'],
      ['Sources', '/sources'],
      ['Repositories', '/repositories'],
      ['Files', '/files'],
      ['Issues', '/issues'],
    ]);
    const groups = Array.from(root.querySelectorAll('hlm-sidebar [hlmSidebarGroup]'));
    expect(
      groups.map((group) => [
        group.querySelector('[hlmSidebarGroupLabel]')?.textContent?.trim(),
        ...Array.from(group.querySelectorAll('a')).map((a) => a.textContent?.trim()),
      ]),
    ).toEqual([
      [undefined, 'People', 'Places', 'Memos'],
      ['Evidence', 'Citations', 'Sources', 'Repositories', 'Files'],
      [undefined, 'Issues'],
    ]);

    TestBed.inject(SessionService).user.set({ userId: 'u2', userName: 'vi', role: 'guest' });
    fixture.detectChanges();
    expect(sidebarItems(root).map(([label]) => label)).not.toContain('Issues');
    expect(root.querySelectorAll('hlm-sidebar [hlmSidebarGroup]').length).toBe(2);
  });

  it('shows the number of open issues beside Issues to whoever reads everything', async () => {
    const fixture = TestBed.createComponent(App);
    const root = await openTree('/', fixture);
    const badge = () => root.querySelector('hlm-sidebar [hlmSidebarMenuBadge]');
    async function counted(open: number): Promise<void> {
      (await pendingRequest(http, '/api/issues/counts')).flush({ open, openPrivacy: 0 });
      await fixture.whenStable();
      fixture.detectChanges();
    }

    expect(badge()).toBeNull();
    await counted(12);
    // Beside the Issues link and not inside it, so that the link's name stays the page's.
    expect(badge()!.previousElementSibling?.getAttribute('href')).toBe('/issues');
    expect(badge()!.textContent!.replace(/\s+/g, ' ').trim()).toBe('12 open issues');
    expect(badge()!.querySelector('.sr-only')?.textContent?.trim()).toBe('open issues');

    TestBed.inject(IssueUpdates).bump();
    await counted(0);
    expect(badge()).toBeNull();

    TestBed.inject(SessionService).user.set({ userId: 'u1', userName: 'owner', role: 'guest' });
    await fixture.whenStable();
    TestBed.inject(IssueUpdates).bump();
    await fixture.whenStable();
    fixture.detectChanges();
    expect(badge()).toBeNull();
    http.expectNone('/api/issues/counts');
  });

  it('shows a viewer Issues with the number open', async () => {
    const fixture = TestBed.createComponent(App);
    const harness = await RouterTestingHarness.create();
    await signedIn(harness.navigateByUrl('/'), fixture, 'viewer');
    const root = fixture.nativeElement as HTMLElement;
    expect(sidebarItems(root)).toContainEqual(['Issues', '/issues']);

    (await pendingRequest(http, '/api/issues/counts')).flush({ open: 3, openPrivacy: 1 });
    await settled(fixture);
    expect(root.querySelector('hlm-sidebar [hlmSidebarMenuBadge]')!.textContent!.replace(/\s+/g, ' ').trim()).toBe('3 open issues');
  });

  it('shows the Admin item, after Issues, only to an admin', async () => {
    const lastGroup = (root: HTMLElement) => Array.from(root.querySelectorAll('hlm-sidebar [hlmSidebarGroup]')).at(-1)!;
    const lastGroupLinks = (root: HTMLElement) =>
      Array.from(lastGroup(root).querySelectorAll('a')).map((a) => [a.textContent?.trim(), a.getAttribute('href')]);

    const adminFixture = TestBed.createComponent(App);
    const harness = await RouterTestingHarness.create();
    const navigation = harness.navigateByUrl('/admin/users');
    (await pendingRequest(http, '/api/auth/me')).flush({ userId: 'u1', userName: 'owner', role: 'admin' });
    (await openRequest(http, (r) => r.url === '/api/admin/users')).flush({ results: [], total: 0, page: 1, pageSize: 50, rolesFromGroups: false, facets: { role: { admin: 0, editor: 0, viewer: 0, guest: 0, none: 0 } } });
    await navigation;
    await adminFixture.whenStable();
    adminFixture.detectChanges();
    const adminRoot = adminFixture.nativeElement as HTMLElement;
    expect(lastGroup(adminRoot).querySelector('button')?.textContent?.trim()).toBe('Admin');
    expect(lastGroupLinks(adminRoot)).toEqual([
      ['Issues', '/issues'],
      ['Users', '/admin/users'],
      ['Access', '/admin/access'],
      ['System', '/admin/system'],
    ]);
    const trail = adminRoot.querySelector('nav[aria-label="Breadcrumb"]')!;
    expect(Array.from(trail.querySelectorAll('li:not([hlmBreadcrumbSeparator])')).map((li) => li.textContent?.trim())).toEqual(['Admin', 'Users']);
    expect(trail.querySelector('a')).toBeNull();

    TestBed.inject(SessionService).user.set({ userId: 'u2', userName: 'ed', role: 'editor' });
    adminFixture.detectChanges();
    expect(lastGroup(adminRoot).querySelector('button')).toBeNull();
    expect(lastGroupLinks(adminRoot)).toEqual([['Issues', '/issues']]);

    const router = TestBed.inject(Router);
    await router.navigateByUrl('/waiting');
    const opened = router.navigateByUrl('/admin/users');
    (await pendingRequest(http, '/api/auth/me')).flush({ userId: 'u2', userName: 'ed', role: 'editor' });
    await opened;
    await adminFixture.whenStable();
    expect(router.url).toBe('/');
    http.expectNone((r) => r.url === '/api/admin/users');
  });

  describe('the Admin item', () => {
    beforeEach(() => localStorage.removeItem('kapwa.sidebar.admin'));
    afterEach(() => localStorage.removeItem('kapwa.sidebar.admin'));

    /** Opens `url` as an admin, and returns what goes to another page and what reads and presses the Admin item. */
    async function openAsAdmin(url: string) {
      const fixture = TestBed.createComponent(App);
      const harness = await RouterTestingHarness.create();
      const goTo = (target: string) => signedIn(harness.navigateByUrl(target), fixture, 'admin');
      const settle = () => settled(fixture);
      await goTo(url);
      const root = fixture.nativeElement as HTMLElement;
      const label = () => root.querySelector<HTMLButtonElement>('hlm-sidebar button[hlmCollapsibleTrigger]')!;
      return {
        goTo,
        settle,
        isOpen: () => {
          const content = root.querySelector('hlm-sidebar hlm-collapsible-content')!;
          expect(content.hasAttribute('inert')).toBe(label().getAttribute('aria-expanded') === 'false');
          return !content.hasAttribute('inert');
        },
        press: async () => {
          label().click();
          await settle();
        },
      };
    }

    it('is closed until it is opened, which the browser keeps', async () => {
      const admin = await openAsAdmin('/sources');
      expect(admin.isOpen()).toBe(false);
      await admin.press();
      expect(admin.isOpen()).toBe(true);
      expect(localStorage.getItem('kapwa.sidebar.admin')).toBe('open');
    });

    it('is open on a visit after it was left open, and closing it is kept too', async () => {
      localStorage.setItem('kapwa.sidebar.admin', 'open');
      const admin = await openAsAdmin('/sources');
      expect(admin.isOpen()).toBe(true);
      await admin.press();
      expect(admin.isOpen()).toBe(false);
      expect(localStorage.getItem('kapwa.sidebar.admin')).toBe('closed');
    });

    it('opens on an admin page, can be closed there, and is as it was left on the other pages', async () => {
      const admin = await openAsAdmin('/sources');
      await admin.goTo('/admin/users');
      expect(admin.isOpen()).toBe(true);
      await admin.goTo('/sources');
      expect(admin.isOpen()).toBe(false);

      await admin.goTo('/admin/users');
      await admin.press();
      expect(admin.isOpen()).toBe(false);
    });
  });

  it('marks the sidebar item of the kind of record the page shows', async () => {
    const fixture = TestBed.createComponent(App);
    const root = await openTree('/sources', fixture);
    const current = Array.from(root.querySelectorAll('hlm-sidebar [hlmSidebarContent] a[aria-current="page"]'));
    expect(current.map((a) => a.textContent?.trim())).toEqual(['Sources']);
    expect(current[0].getAttribute('data-active')).toBe('true');
  });

  it('marks Repositories in the sidebar on the Repositories page', async () => {
    const fixture = TestBed.createComponent(App);
    const root = await openTree('/repositories', fixture);
    const items = Array.from(root.querySelectorAll('hlm-sidebar [hlmSidebarContent] a'));
    expect(items[5].textContent?.trim()).toBe('Repositories');
    expect(items[5].getAttribute('aria-current')).toBe('page');
    expect(root.querySelectorAll('hlm-sidebar [hlmSidebarContent] a[aria-current="page"]').length).toBe(1);
  });

  it('marks Files in the sidebar on the Files page', async () => {
    const fixture = TestBed.createComponent(App);
    const root = await openTree('/files', fixture);
    const items = Array.from(root.querySelectorAll('hlm-sidebar [hlmSidebarContent] a'));
    expect(items[6].textContent?.trim()).toBe('Files');
    expect(items[6].getAttribute('aria-current')).toBe('page');
    expect(root.querySelectorAll('hlm-sidebar [hlmSidebarContent] a[aria-current="page"]').length).toBe(1);
  });

  it('starts the trail of the Files page with Files alone, unlinked', async () => {
    const fixture = TestBed.createComponent(App);
    const root = await openTree('/files', fixture);
    const trail = root.querySelector('nav[aria-label="Breadcrumb"]')!;
    expect(trail.textContent?.trim()).toBe('Files');
    expect(trail.querySelector('a')).toBeNull();
  });

  it('offers nothing that adds a record, in the sidebar or the header', async () => {
    const fixture = TestBed.createComponent(App);
    const root = await openTree('/sources', fixture);
    const frame = [root.querySelector('hlm-sidebar')!, root.querySelector('header')!];
    expect(frame.flatMap((part) => Array.from(part.querySelectorAll('a[href$="/new"]')))).toEqual([]);
    expect(root.querySelector('header')!.textContent).not.toContain('New');
  });

  it('says in a toast when signing out failed, and stays on the page', async () => {
    const shown = vi.spyOn(TestBed.inject(Toasts), 'error').mockImplementation(() => undefined);
    const fixture = TestBed.createComponent(App);
    const root = await openTree('/', fixture);
    (await menuItem(root, fixture, 'Sign out'))!.click();
    (await pendingRequest(http, '/api/auth/logout')).flush(null, { status: 500, statusText: 'Server Error' });
    await fixture.whenStable();
    fixture.detectChanges();

    expect(shown).toHaveBeenCalledExactlyOnceWith('Could not sign out. Try again.');
    expect(root.querySelector('main [role="alert"]')).toBeNull();
    expect(TestBed.inject(Router).url).toBe('/');
  });

  it('says in a toast when signing out from the waiting page failed, once, and stays there', async () => {
    const shown = vi.spyOn(TestBed.inject(Toasts), 'error').mockImplementation(() => undefined);
    const fixture = TestBed.createComponent(App);
    const harness = await RouterTestingHarness.create();
    const navigation = harness.navigateByUrl('/');
    (await pendingRequest(http, '/api/auth/me')).flush({ userId: 'u3', userName: 'newcomer', role: 'none' });
    (await pendingRequest(http, '/api/access')).flush({ publicAccess: false });
    await navigation;
    await fixture.whenStable();
    fixture.detectChanges();
    Array.from(harness.routeNativeElement!.querySelectorAll('button'))
      .find((button) => button.textContent?.trim() === 'Sign out')!
      .click();
    (await pendingRequest(http, '/api/auth/logout')).flush(null, { status: 500, statusText: 'Server Error' });
    await fixture.whenStable();
    fixture.detectChanges();

    expect(shown).toHaveBeenCalledExactlyOnceWith('Could not sign out. Try again.');
    expect(TestBed.inject(Router).url).toBe('/waiting');
  });

  it('closes an open dialog when another page is opened', async () => {
    const fixture = TestBed.createComponent(App);
    const root = await openTree('/', fixture);
    (await menuItem(root, fixture, 'Theme'))!.click();
    await fixture.whenStable();
    fixture.detectChanges();
    expect(document.body.querySelector('app-theme-dialog')).toBeTruthy();

    await signedIn(TestBed.inject(Router).navigateByUrl('/persons/p1'), fixture);
    expect(document.body.querySelector('app-theme-dialog')).toBeNull();
    expect(document.body.querySelector('.cdk-overlay-backdrop')).toBeNull();
  });

  describe('leaving a page', () => {
    const owner = { userId: 'u1', userName: 'owner', role: 'editor' };
    const dialog = () => document.body.querySelector<HTMLElement>('app-new-person-dialog');
    const name = () => document.body.querySelector<HTMLInputElement>('#person-name')!;
    const path = () => TestBed.inject(Location).path();
    const router = () => TestBed.inject(Router);

    afterEach(() => clearOverlays());

    /** The app with a router that follows the history, at the start page and then at each of `urls`. */
    async function openAt(...urls: string[]): Promise<ComponentFixture<App>> {
      const fixture = TestBed.createComponent(App);
      fixture.autoDetectChanges();
      router().setUpLocationChangeListener();
      for (const url of ['/', ...urls]) {
        await signedIn(router().navigateByUrl(url), fixture);
      }
      return fixture;
    }

    async function openNewPerson(): Promise<void> {
      TestBed.inject(NewRecords).create('persons');
      await dialogDrawn('app-new-person-dialog');
    }

    /** Gives a navigation that asks for nothing the time to be dropped or to end. */
    const settle = () => new Promise((resolve) => setTimeout(resolve, 20));

    it('asks before Back leaves a changed dialog, and keeps the history when the answer is no', async () => {
      const fixture = await openAt('/persons/p1');
      await openNewPerson();
      typeInto('#person-name', 'Ana Reyes');

      TestBed.inject(Location).back();
      await answerDiscardQuestion('Keep editing');
      await vi.waitFor(() => expect(path()).toBe('/persons/p1'));
      await settle();
      expect(router().url).toBe('/persons/p1');
      expect(name().value).toBe('Ana Reyes');

      TestBed.inject(Location).back();
      await answerDiscardQuestion('Discard');
      await vi.waitFor(() => expect(router().url).toBe('/'));
      await fixture.whenStable();
      // The history gives the start page's path as nothing.
      expect(path()).toBe('');
      expect(dialog()).toBeNull();
    });

    it('closes an untouched dialog on Back unasked', async () => {
      await openAt('/persons/p1');
      await openNewPerson();

      TestBed.inject(Location).back();
      await vi.waitFor(() => expect(router().url).toBe('/'));
      await vi.waitFor(() => expect(dialog()).toBeNull());
      expect(document.body.querySelector(confirmDialog)).toBeNull();
    });

    it("does not leave the page while a dialog's save is sent", async () => {
      await openAt('/persons/p1');
      await openNewPerson();
      typeInto('#person-name', 'Ana Reyes');
      findButton(dialog()!, 'Save')!.click();
      const post = await pendingRequest(http, '/api/persons');

      TestBed.inject(Location).back();
      await settle();
      expect(router().url).toBe('/persons/p1');
      expect(path()).toBe('/persons/p1');
      expect(dialog()).not.toBeNull();
      expect(document.body.querySelector(confirmDialog)).toBeNull();

      // The new record's page opens although the dialog that saved it has only just closed.
      post.flush({ id: 'p9' });
      await vi.waitFor(() => expect(router().url).toBe('/persons/p9'));
      await vi.waitFor(() => expect(dialog()).toBeNull());
      expect(document.body.querySelector(confirmDialog)).toBeNull();
    });

    /** Answers the checks a guard makes once the session has ended and public access is off. */
    async function sessionEnded(): Promise<void> {
      await answerNoSession(http);
      // The sign-in page's own guard asks again.
      await answerNoSession(http);
      await vi.waitFor(() => expect(router().url).toBe('/sign-in?returnUrl=%2F'));
      await settle();
    }

    it('opens the sign-in page in place of the page Back went to when the session has ended', async () => {
      await openAt('/persons/p1');
      TestBed.inject(SessionService).forget();

      TestBed.inject(Location).back();
      await sessionEnded();

      expect(path()).toBe('/sign-in?returnUrl=%2F');
    });

    it('asks once when Back finds the session ended behind a changed dialog, and leaves nothing to warn about', async () => {
      await openAt('/persons/p1');
      await openNewPerson();
      typeInto('#person-name', 'Ana Reyes');
      TestBed.inject(SessionService).forget();

      TestBed.inject(Location).back();
      await answerDiscardQuestion('Discard');
      await sessionEnded();

      expect(path()).toBe('/sign-in?returnUrl=%2F');
      expect(TestBed.inject(OpenEdits).changed()).toBe(false);
      expect(document.body.querySelector(confirmDialog)).toBeNull();
    });

    it('warns before the tab closes only while a dialog holds a change', async () => {
      /** Whether the browser would ask before it reloads or closes the tab. */
      const warns = () => !window.dispatchEvent(new Event('beforeunload', { cancelable: true }));
      await openAt('/persons/p1');
      await openNewPerson();
      expect(warns()).toBe(false);
      typeInto('#person-name', 'Ana Reyes');
      expect(warns()).toBe(true);
      cancelDialog('app-new-person-dialog');
      await answerDiscardQuestion('Discard');
      await dialogGone('app-new-person-dialog');
      expect(warns()).toBe(false);

      await openNewPerson();
      typeInto('#person-name', 'Ana Reyes');
      TestBed.inject(Location).back();
      await answerDiscardQuestion('Discard');
      expect(warns()).toBe(false);
      await vi.waitFor(() => expect(router().url).toBe('/'));
    });

    it("warns before the tab closes while a dialog's save is sent", async () => {
      await openAt('/persons/p1');
      await openNewPerson();
      typeInto('#person-name', 'Ana Reyes');
      findButton(dialog()!, 'Save')!.click();
      const post = await pendingRequest(http, '/api/persons');
      // Taken back while the save is under way, so that the save alone is left to warn about.
      typeInto('#person-name', '');
      expect(TestBed.inject(OpenEdits).changed()).toBe(false);
      expect(window.dispatchEvent(new Event('beforeunload', { cancelable: true }))).toBe(false);
      post.flush(null, { status: 500, statusText: 'Server Error' });
      expect(window.dispatchEvent(new Event('beforeunload', { cancelable: true }))).toBe(true);
    });

    const sheetBackdrop = () => document.body.querySelector('.cdk-overlay-backdrop');

    /** The app gone from a person to a file, with the file's sheet open. */
    async function openFileSheet(): Promise<ComponentFixture<App>> {
      const fixture = await openAt('/persons/p1', '/files?file=m1');
      (await openRequest(http, (r) => r.url === '/api/files/list')).flush({
        results: [
          {
            id: 'm1',
            sourceId: 's1',
            contentType: 'application/pdf',
            byteSize: 2048,
            uploadedAt: '2026-12-01T10:00:00Z',
            repositoryIds: [],
            untrusted: { name: 'Register scan', originalFileName: 'scan.pdf', sourceTitle: 'Baptism register', repositoryNames: [] },
          },
        ],
        total: 1,
        page: 1,
        pageSize: 50,
        facets: { type: { jpeg: 0, png: 0, webp: 0, tiff: 0, pdf: 1, zip: 0, other: 0 } },
      });
      await vi.waitFor(() => expect(sheetBackdrop()).not.toBeNull());
      await fixture.whenStable();
      return fixture;
    }

    it('goes Back from an open file sheet to the page before', async () => {
      await openFileSheet();

      TestBed.inject(Location).back();
      await vi.waitFor(() => expect(router().url).toBe('/persons/p1'));
      await settle();
      expect(path()).toBe('/persons/p1');
      await vi.waitFor(() => expect(sheetBackdrop()).toBeNull());
    });

    it('opens the file sheet again when the page asked for cannot be loaded', async () => {
      const fixture = await openFileSheet();
      const gone = () => Promise.reject(new Error('The page has been replaced by a newer build.'));
      router().resetConfig([{ path: 'gone', loadComponent: gone }, ...routes]);

      await expect(router().navigateByUrl('/gone')).rejects.toThrow('newer build');
      await fixture.whenStable();
      expect(router().url).toBe('/files?file=m1');
      await vi.waitFor(() => expect(document.body.querySelector('hlm-sheet-content[data-state="open"]')).not.toBeNull());
    });
  });

  it('keeps an open dialog when a navigation changes only the query or the fragment', async () => {
    const fixture = TestBed.createComponent(App);
    const root = await openTree('/', fixture);
    (await menuItem(root, fixture, 'Theme'))!.click();
    await fixture.whenStable();
    fixture.detectChanges();

    await TestBed.inject(Router).navigateByUrl('/?view=citations#top');
    await fixture.whenStable();
    fixture.detectChanges();
    expect(TestBed.inject(Router).url).toBe('/?view=citations#top');
    expect(document.body.querySelector('app-theme-dialog')).toBeTruthy();
  });

  it('says in the trail when the page could not be loaded', async () => {
    const fixture = TestBed.createComponent(App);
    const root = await openTree('/persons/p1', fixture);
    (await pendingRequest(http, '/api/persons/p1')).flush('down', { status: 500, statusText: 'Server Error' });
    await fixture.whenStable();
    fixture.detectChanges();
    const trail = root.querySelector('nav[aria-label="Breadcrumb"]')!;
    expect(trail.textContent).toContain('Could not load');
  });

  it('shows no sidebar until someone is signed in', async () => {
    const fixture = TestBed.createComponent(App);
    await fixture.whenStable();
    const root = fixture.nativeElement as HTMLElement;
    expect(root.querySelector('hlm-sidebar')).toBeNull();
    expect(root.querySelector('button[aria-label="Account menu"]')).toBeNull();
  });

  it('keeps the page to come back to in the Sign in link while the sign-in page is open', async () => {
    const access = { publicAccess: true, sourceFiles: true, memos: true, sharedPasswords: true };
    const fixture = TestBed.createComponent(App);
    const harness = await RouterTestingHarness.create();
    const navigation = harness.navigateByUrl('/sign-in?returnUrl=%2Fpersons%2Fp1');
    await answerNoSession(http, access);
    await navigation;
    await fixture.whenStable();
    fixture.detectChanges();
    const links = Array.from((fixture.nativeElement as HTMLElement).querySelectorAll('hlm-sidebar a'));
    const signIn = links.find((a) => a.textContent?.trim() === 'Sign in');
    expect(signIn?.getAttribute('href')).toBe('/sign-in?returnUrl=%2Fpersons%2Fp1');
  });

  it('has a Sign in button in the header for someone with no session, except on the sign-in page', async () => {
    const access = { publicAccess: true, sharedPasswords: true };
    const fixture = TestBed.createComponent(App);
    const root = fixture.nativeElement as HTMLElement;
    const button = () => root.querySelector('header a[href^="/sign-in"]');
    const harness = await RouterTestingHarness.create();
    await withoutSession(harness.navigateByUrl('/persons/p1/tree'), fixture, access);
    expect(button()?.textContent?.trim()).toBe('Sign in');
    expect(button()?.getAttribute('href')).toBe('/sign-in?returnUrl=%2Fpersons%2Fp1%2Ftree');

    await withoutSession(harness.navigateByUrl('/sign-in'), fixture, access);
    expect(button()).toBeNull();
  });

  it('keeps the search button an icon in a wider window beside the Sign in button', async () => {
    const fixture = TestBed.createComponent(App);
    const root = fixture.nativeElement as HTMLElement;
    /** The widths the search box is hidden at, then those the icon is hidden at. */
    const hiddenAt = () =>
      Array.from(root.querySelectorAll('header button[aria-label="Search"]')).map((button) =>
        Array.from(button.classList).filter((name) => name.endsWith(':hidden')).sort(),
      );
    const harness = await RouterTestingHarness.create();
    await withoutSession(harness.navigateByUrl('/persons/p1/tree'), fixture, { publicAccess: true });
    expect(hiddenAt()).toEqual([['max-lg:hidden', 'max-md:hidden'], ['lg:hidden']]);

    TestBed.inject(SessionService).user.set({ userId: 'u1', userName: 'owner', role: 'editor' });
    await settled(fixture);
    expect(hiddenAt()).toEqual([['max-md:hidden'], ['md:hidden']]);
  });

  it('has no Sign in button in the header until the first page has opened', async () => {
    const fixture = TestBed.createComponent(App);
    const root = fixture.nativeElement as HTMLElement;
    TestBed.inject(SessionService).publicAccess.set(true);
    await settled(fixture);
    expect(root.querySelector('header button[aria-label="Search"]')).not.toBeNull();
    expect(root.querySelector('header a[href^="/sign-in"]')).toBeNull();
  });

  it('leaves the sidebar item out of a trail of three on a phone only beside the Sign in button', async () => {
    const fixture = TestBed.createComponent(App);
    const root = fixture.nativeElement as HTMLElement;
    /** Whether a phone leaves out each part of the trail, separators included. */
    const leftOut = () =>
      Array.from(root.querySelectorAll('nav[aria-label="Breadcrumb"] li')).map((li) => li.classList.contains('max-sm:hidden'));
    const harness = await RouterTestingHarness.create();
    await withoutSession(harness.navigateByUrl('/persons/p1/tree'), fixture, { publicAccess: true });
    expect(leftOut()).toEqual([true, true, false, false, false]);

    await harness.navigateByUrl('/persons/p1');
    await settled(fixture);
    expect(leftOut()).toEqual([false, false, false]);

    TestBed.inject(SessionService).user.set({ userId: 'u1', userName: 'owner', role: 'editor' });
    await harness.navigateByUrl('/persons/p1/tree');
    await settled(fixture);
    expect(leftOut()).toEqual([false, false, false, false, false]);
    expect(root.querySelector('header a[href^="/sign-in"]')).toBeNull();
  });

  it('shows someone with no session the record kinds and a Sign in link while public access is on and a user with no role only the name while it is off', async () => {
    const publicFixture = TestBed.createComponent(App);
    const publicHarness = await RouterTestingHarness.create();
    const visit = publicHarness.navigateByUrl('/');
    await answerNoSession(http, { publicAccess: true, sourceFiles: true, memos: true });
    await visit;
    await publicFixture.whenStable();
    publicFixture.detectChanges();
    const reader = publicFixture.nativeElement as HTMLElement;
    expect(sidebarItems(reader).map(([label]) => label)).toEqual(['People', 'Places', 'Memos', 'Citations', 'Sources', 'Repositories', 'Files']);
    const signIn = Array.from(reader.querySelectorAll('hlm-sidebar a')).find((a) => a.textContent?.trim() === 'Sign in');
    expect(signIn?.getAttribute('href')).toBe('/sign-in?returnUrl=%2F');
    expect(reader.querySelector('button[aria-label="Account menu"]')).toBeNull();
    expect(TestBed.inject(Router).url).toBe('/');

    TestBed.inject(SessionService).forget();
    const wait = publicHarness.navigateByUrl('/places');
    (await pendingRequest(http, '/api/auth/me')).flush({ userId: 'u3', userName: 'newcomer', role: 'none' });
    (await pendingRequest(http, '/api/access')).flush({ publicAccess: false });
    await wait;
    await publicFixture.whenStable();
    publicFixture.detectChanges();
    const waiting = reader;
    expect(TestBed.inject(Router).url).toBe('/waiting');
    expect(waiting.querySelector('hlm-sidebar')).toBeNull();
    expect(sidebarItems(waiting)).toEqual([]);
    expect(waiting.querySelector('header button[aria-label="Search"]')).toBeNull();
    expect(waiting.querySelector('button[aria-label="Account menu"]')).toBeNull();
    expect(waiting.querySelector('header h1')?.textContent?.trim()).toBe('Kapwa');
  });

  it('leaves Memos and Files out of the sidebar for a reader who is given none, and still names their pages', async () => {
    const fixture = TestBed.createComponent(App);
    const harness = await RouterTestingHarness.create();
    const root = fixture.nativeElement as HTMLElement;
    const settle = async (navigation: Promise<unknown>): Promise<void> => {
      await navigation;
      await fixture.whenStable();
      fixture.detectChanges();
    };

    const visit = harness.navigateByUrl('/memos');
    await answerNoSession(http, { publicAccess: true });
    await settle(visit);
    expect(sidebarItems(root).map(([label]) => label)).toEqual(['People', 'Places', 'Citations', 'Sources', 'Repositories']);
    expect(root.querySelector('nav[aria-label="Breadcrumb"]')!.textContent?.trim()).toBe('Memos');

    // A guest is told with who they are, each kind by its own switch.
    TestBed.inject(SessionService).forget();
    const view = harness.navigateByUrl('/places');
    (await pendingRequest(http, '/api/auth/me')).flush({ userId: 'u2', userName: 'vi', role: 'guest', sourceFiles: false, memos: true });
    await settle(view);
    expect(sidebarItems(root).map(([label]) => label)).toEqual(['People', 'Places', 'Memos', 'Citations', 'Sources', 'Repositories']);
  });

  it('offers the theme and signing out in the user menu', async () => {
    const fixture = TestBed.createComponent(App);
    const root = await openTree('/', fixture);
    expect(await menuItem(root, fixture, 'Theme')).toBeTruthy();
    expect(await menuItem(root, fixture, 'Sign out')).toBeTruthy();
  });

  it('signs out with a POST and stays signed out', async () => {
    const fixture = TestBed.createComponent(App);
    const harness = await RouterTestingHarness.create();
    const navigation = harness.navigateByUrl('/');
    (await pendingRequest(http, '/api/auth/me')).flush({ userId: 'u1', userName: 'owner', role: 'editor' });
    await navigation;
    await fixture.whenStable();
    fixture.detectChanges();

    const root = fixture.nativeElement as HTMLElement;
    const item = await menuItem(root, fixture, 'Sign out');
    expect(item).toBeTruthy();
    item!.click();

    const logout = await pendingRequest(http, '/api/auth/logout');
    expect(logout.request.method).toBe('POST');
    logout.flush(null, { status: 204, statusText: 'No Content' });

    /** Answers one session check for someone with no session, where only an account signs in. */
    const noSession = () => answerNoSession(http, { accountSignIn: true });

    await noSession();
    await vi.waitFor(() => expect(TestBed.inject(Router).url).toBe('/sign-in'));
    await settled(fixture);
    // The harness's outlet draws the page, outside the app's own element.
    const page = () => harness.routeNativeElement!;
    harness.detectChanges();
    expect(page().textContent).toContain('You are signed out of Kapwa.');
    expect(Array.from(page().querySelectorAll('a')).some((a) => a.textContent?.trim() === 'Sign in with an account')).toBe(true);

    const opened = harness.navigateByUrl('/places');
    await noSession();
    await opened;
    await settled(fixture);
    harness.detectChanges();
    expect(TestBed.inject(Router).url).toBe('/sign-in?returnUrl=%2Fplaces');
    expect(page().textContent).not.toContain('You are signed out');
  });

  it('loads the sign-in page afresh when it cannot be opened after signing out', async () => {
    const assign = vi.spyOn(TestBed.inject(BrowserLocation), 'assign').mockImplementation(() => undefined);
    const fixture = TestBed.createComponent(App);
    const root = await openTree('/', fixture);
    (await menuItem(root, fixture, 'Sign out'))!.click();
    (await pendingRequest(http, '/api/auth/logout')).flush(null, { status: 204, statusText: 'No Content' });
    (await pendingRequest(http, '/api/auth/me')).flush(null, { status: 500, statusText: 'Server Error' });
    await vi.waitFor(() => expect(assign).toHaveBeenCalledExactlyOnceWith('/sign-in'));
  });

  it('offers search from the header on every signed-in page', async () => {
    const fixture = TestBed.createComponent(App);
    const root = await openTree('/', fixture);
    const searchButtons = () => Array.from(root.querySelectorAll<HTMLButtonElement>('header button[aria-label="Search"]'));
    expect(root.querySelector('header input[type="search"]')).toBeNull();
    expect(searchButtons()).toHaveLength(2);
    const wide = searchButtons().find((button) => button.textContent?.includes('Search…'));
    expect(wide?.querySelector('kbd')?.textContent?.trim()).toBe(TestBed.inject(Keyboard).shortcut('K'));

    wide!.click();
    fixture.detectChanges();
    await vi.waitFor(() => expect(document.querySelectorAll('[role="dialog"] button[role="option"]').length).toBeGreaterThan(0));

    await signedIn(TestBed.inject(Router).navigateByUrl('/persons/p1'), fixture);
    expect(searchButtons()).toHaveLength(2);
  });

  it('starts the tab order with a link that skips to the page content', async () => {
    const fixture = TestBed.createComponent(App);
    const root = await openTree('/', fixture);
    document.body.appendChild(root);
    const router = TestBed.inject(Router);
    const url = router.url;

    const first = root.querySelector('a[href],button,input,select,textarea,[tabindex]:not([tabindex="-1"])');
    expect(first?.tagName).toBe('A');
    expect(first?.textContent?.trim()).toBe('Skip to content');
    expect(first?.getAttribute('href')).toMatch(/#content$/);

    const content = root.querySelector<HTMLElement>('#content');
    expect(content).toBeTruthy();
    expect(content!.getAttribute('tabindex')).toBe('-1');
    // The content is where the keyboard lands, not a control, so it draws no focus outline around the whole page.
    expect(content!.classList.contains('focus-visible:outline-none')).toBe(true);
    // The routed page is drawn beside the outlet, so the outlet inside the content holds the page.
    expect(content!.querySelector('router-outlet')).toBeTruthy();

    (first as HTMLAnchorElement).click();
    await fixture.whenStable();
    expect(router.url).toBe(url);
    expect(document.activeElement).toBe(content);
    root.remove();
  });

  it('offers no skip link to someone signed out', async () => {
    const fixture = TestBed.createComponent(App);
    const harness = await RouterTestingHarness.create();
    await harness.navigateByUrl('/waiting');
    await fixture.whenStable();
    fixture.detectChanges();
    const root = fixture.nativeElement as HTMLElement;
    expect(Array.from(root.querySelectorAll('a')).some((a) => a.textContent?.trim() === 'Skip to content')).toBe(false);
  });

  /** Makes the app find that a newer build is being served, and draws what it shows for that. */
  async function findUpdate(fixture: ComponentFixture<App>): Promise<void> {
    const checking = TestBed.inject(AppUpdate).check();
    http.expectOne('/').flush('<html><head><script src="main-BBBB.js" type="module"></script></head></html>');
    await checking;
    await fixture.whenStable();
    fixture.detectChanges();
  }

  const footerButton = (root: HTMLElement, name: string) =>
    Array.from(root.querySelectorAll<HTMLButtonElement>('hlm-sidebar [hlmSidebarFooter] button')).find(
      (b) => (b.getAttribute('aria-label') ?? b.textContent?.trim()) === name,
    );

  it('offers a reload in the sidebar once a newer build is served', async () => {
    const reload = vi.spyOn(TestBed.inject(AppUpdate), 'reload').mockImplementation(() => undefined);
    const fixture = TestBed.createComponent(App);
    const root = await openTree('/', fixture);
    expect(footerButton(root, 'Reload to update')).toBeUndefined();

    await findUpdate(fixture);
    footerButton(root, 'Reload to update')!.click();

    expect(reload).toHaveBeenCalledOnce();
  });

  it.each<[string, () => EventTarget, string]>([
    ['window', () => window, 'focus'],
    ['tab', () => document, 'visibilitychange'],
  ])('asks who is signed in on the first page opened after the user comes back to the %s', async (_, target, event) => {
    const fixture = TestBed.createComponent(App);
    const root = await openTree('/', fixture);
    TestBed.inject(SessionService).publicAccess.set(true);
    target().dispatchEvent(new Event(event));
    http.expectNone('/api/auth/me');

    // Signed out in another tab. The page opens all the same, since anyone may read, and now offers to sign in.
    const router = TestBed.inject(Router);
    const opened = router.navigateByUrl('/persons/p1');
    await answerNoSession(http, { publicAccess: true });
    await opened;
    await fixture.whenStable();
    fixture.detectChanges();
    expect(root.querySelector('button[aria-label="Account menu"]')).toBeNull();
    expect(Array.from(root.querySelectorAll('hlm-sidebar a')).some((a) => a.textContent?.trim() === 'Sign in')).toBe(true);

    await router.navigateByUrl('/persons/p2');
    http.expectNone('/api/auth/me');
  });

  it('keeps the live hub connected for as long as the tree may be read', async () => {
    const fixture = TestBed.createComponent(App);
    await fixture.whenStable();
    const hub = TestBed.inject(FakeLiveHub);
    expect(hub.open).toBe(false);

    await openTree('/', fixture);
    expect(hub.open).toBe(true);

    TestBed.inject(SessionService).user.set(null);
    await fixture.whenStable();
    expect(hub.open).toBe(false);

    TestBed.inject(SessionService).publicAccess.set(true);
    await fixture.whenStable();
    expect(hub.open).toBe(true);
  });

  it('connects to the live hub anew when the user reads everything from now on, or no longer', async () => {
    const fixture = TestBed.createComponent(App);
    const hub = TestBed.inject(FakeLiveHub);
    const user = TestBed.inject(SessionService).user;
    user.set({ userId: 'u1', userName: 'ana', role: 'guest' });
    await fixture.whenStable();
    expect([hub.open, hub.connections]).toEqual([true, 1]);

    // The hub tells only a connection that a viewer, an editor or an admin opened that the issues changed.
    user.set({ userId: 'u1', userName: 'ana', role: 'viewer' });
    await fixture.whenStable();
    expect([hub.open, hub.connections]).toEqual([true, 2]);

    user.set({ userId: 'u1', userName: 'ana', role: 'editor' });
    await fixture.whenStable();
    expect(hub.connections).toBe(2);

    user.set({ userId: 'u1', userName: 'ana', role: 'guest' });
    await fixture.whenStable();
    expect([hub.open, hub.connections]).toEqual([true, 3]);
  });

  /** The trail's links, each with where it leads, in order. */
  const trailLinks = (root: HTMLElement) =>
    Array.from(root.querySelectorAll('nav[aria-label="Breadcrumb"] a')).map((a) => [a.textContent?.trim(), a.getAttribute('href')]);

  /** Opens an address through the app's own outlet, so that the page it shows is drawn inside the frame. */
  async function openInFrame(url: string, fixture: ComponentFixture<App>): Promise<HTMLElement> {
    fixture.detectChanges();
    await signedIn(TestBed.inject(Router).navigateByUrl(url), fixture);
    return fixture.nativeElement as HTMLElement;
  }

  const startLink = (root: HTMLElement) =>
    Array.from(root.querySelectorAll('#content a')).find((a) => a.textContent?.trim() === 'Go to the start page');

  it('shows Page not found in the normal layout for an unknown address', async () => {
    const fixture = TestBed.createComponent(App);
    const root = await openInFrame('/nonsense', fixture);
    (await pendingRequest(http, '/')).flush('<html><head></head></html>');
    await fixture.whenStable();
    fixture.detectChanges();

    expect(TestBed.inject(Router).url).toBe('/nonsense');
    expect(root.querySelector('hlm-sidebar')).not.toBeNull();
    expect(root.querySelector('#content h1')?.textContent?.trim()).toBe('Page not found');
    expect(root.querySelector('#content')?.textContent).toContain('Nothing is at this address.');
    expect(startLink(root)?.getAttribute('href')).toBe('/');

    await signedIn(TestBed.inject(Router).navigateByUrl('/persons/p1/nonsense'), fixture);
    expect(trailLinks(root)).toEqual([['People', '/persons']]);
    expect(root.querySelector('[hlmBreadcrumbPage]')?.textContent?.trim()).toBe('Page not found');
  });

  it('offers a reload on Page not found when a newer build is served', async () => {
    const reload = vi.spyOn(TestBed.inject(AppUpdate), 'reload').mockImplementation(() => undefined);
    const fixture = TestBed.createComponent(App);
    const root = await openInFrame('/nonsense', fixture);
    (await pendingRequest(http, '/')).flush('<html><head><script src="main-BBBB.js" type="module"></script></head></html>');
    await vi.waitFor(() => expect(TestBed.inject(AppUpdate).available()).toBe(true));
    await fixture.whenStable();
    fixture.detectChanges();

    expect(root.querySelector('#content')?.textContent).toContain('Kapwa has been updated. Reload to get the latest version.');
    expect(startLink(root)).toBeUndefined();
    Array.from(root.querySelectorAll<HTMLButtonElement>('#content button'))
      .find((b) => b.textContent?.trim() === 'Reload')!
      .click();
    expect(reload).toHaveBeenCalledOnce();
  });

  it('sends a user with no role from an unknown address to wait for access', async () => {
    const fixture = TestBed.createComponent(App);
    const harness = await RouterTestingHarness.create();
    const navigation = harness.navigateByUrl('/nonsense');
    (await pendingRequest(http, '/api/auth/me')).flush({ userId: 'u3', userName: 'newcomer', role: 'none' });
    (await pendingRequest(http, '/api/access')).flush({ publicAccess: false });
    await navigation;
    await fixture.whenStable();
    expect(TestBed.inject(Router).url).toBe('/waiting');
  });

  it('keeps the page in a centred column', async () => {
    const fixture = TestBed.createComponent(App);
    await fixture.whenStable();
    const column = (fixture.nativeElement as HTMLElement).querySelector('main > div');
    expect(column?.classList.contains('mx-auto')).toBe(true);
  });

  describe("the browser tab's title", () => {
    const title = () => TestBed.inject(Title).getTitle();

    it("is the site's name alone on the start page, and follows a new name", async () => {
      const fixture = TestBed.createComponent(App);
      await openTree('/', fixture);
      expect(title()).toBe('Kapwa');

      TestBed.inject(Site).name.set('The Reyes Family');
      await settled(fixture);
      expect(title()).toBe('The Reyes Family');
    });

    it("puts a list's or a page's own name before the site's", async () => {
      const fixture = TestBed.createComponent(App);
      await openTree('/sources', fixture);
      expect(title()).toBe('Sources · Kapwa');

      await signedIn(TestBed.inject(Router).navigateByUrl('/citations/new'), fixture);
      expect(title()).toBe('New citation · Kapwa');

      await signedIn(TestBed.inject(Router).navigateByUrl('/nonsense'), fixture);
      expect(title()).toBe('Page not found · Kapwa');
    });

    it('names an admin page without the Admin item', async () => {
      const fixture = TestBed.createComponent(App);
      const harness = await RouterTestingHarness.create();
      await signedIn(harness.navigateByUrl('/admin/system'), fixture, 'admin');
      expect(title()).toBe('System · Kapwa');
    });

    it('goes by the sidebar item until the record says its name, and never keeps the name of the page before', async () => {
      const fixture = TestBed.createComponent(App);
      await openTree('/sources/s1', fixture);
      expect(title()).toBe('Sources · Kapwa');
      (await pendingRequest(http, '/api/sources/s1')).flush({
        id: 's1',
        version: 1,
        holdings: [],
        files: [],
        untrusted: { title: 'Maribojoc baptisms', notes: null },
        citations: [],
      });
      await settled(fixture);
      expect(title()).toBe('Maribojoc baptisms · Kapwa');

      await signedIn(TestBed.inject(Router).navigateByUrl('/persons/gone'), fixture);
      expect(title()).toBe('People · Kapwa');
      (await pendingRequest(http, '/api/persons/gone')).flush({ code: 'person_not_found', message: 'x' }, { status: 404, statusText: 'Not Found' });
      await settled(fixture);
      expect(title()).toBe('Not found · Kapwa');
    });

    it("puts the view after the person's name", async () => {
      const fixture = TestBed.createComponent(App);
      await openTree('/persons/p1/tree', fixture);
      expect(title()).toBe('People · Kapwa');
      TestBed.inject(PageNames).set('p1', 'Antonio Alagon');
      await settled(fixture);
      expect(title()).toBe('Antonio Alagon, Tree · Kapwa');
    });

    it.each([
      ['f. 84', 'f. 84, Libro de bautismos · Kapwa'],
      [null, 'Libro de bautismos · Kapwa'],
    ])('says where in the source a citation is, when it says: %s', async (locator, expected) => {
      const fixture = TestBed.createComponent(App);
      const root = await openTree('/citations/c1', fixture);
      (await pendingRequest(http, '/api/citations/c1')).flush({
        id: 'c1',
        version: 1,
        source: { id: 's1', holdings: [], isPrivate: false, untrusted: { title: 'Libro de bautismos', notes: null } },
        isPrivate: false,
        untrusted: { locator, notes: null, transcription: null },
        translations: [],
        repositories: [],
        media: [],
        names: [],
        cites: [],
      });
      await settled(fixture);
      expect(title()).toBe(expected);
      expect(root.querySelector('[hlmBreadcrumbPage]')?.textContent?.trim()).toBe('Libro de bautismos');
    });
  });
});
