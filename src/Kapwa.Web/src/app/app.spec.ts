import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter, Router } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { App } from './app';
import { routes } from './app.routes';
import { BrowserLocation } from './core/browser-location';
import { pendingRequest } from './testing/http';

describe('App', () => {
  const assign = vi.fn<(url: string) => void>();
  let http: HttpTestingController;

  beforeEach(async () => {
    assign.mockReset();
    await TestBed.configureTestingModule({
      imports: [App],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter(routes),
        {
          provide: BrowserLocation,
          useValue: { assign, href: () => 'http://localhost:4200/', path: () => '/' },
        },
      ],
    }).compileComponents();
    http = TestBed.inject(HttpTestingController);
  });

  /** Answers the session check a navigation makes, then lets the page settle. */
  async function signedIn(navigation: Promise<unknown>, fixture: ComponentFixture<App>): Promise<void> {
    (await pendingRequest(http, '/api/auth/me')).flush({ userId: 'u1', userName: 'owner' });
    await navigation;
    await fixture.whenStable();
    fixture.detectChanges();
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
    const navigation = harness.navigateByUrl('/trees/t1');
    (await pendingRequest(http, '/api/auth/me')).flush({ userId: 'u1', userName: 'owner' });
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

  it('lists the trees in a sidebar and marks the one that is open', async () => {
    const fixture = TestBed.createComponent(App);
    const root = await openTree('/trees/t2', fixture);
    (await pendingRequest(http, '/api/trees')).flush([
      { id: 't1', name: 'Alagon family', version: 1 },
      { id: 't2', name: 'Ramasola family', version: 1 },
    ]);
    await fixture.whenStable();
    fixture.detectChanges();

    const links = Array.from(root.querySelectorAll('hlm-sidebar nav[aria-label="Trees"] a'));
    expect(links.map((a) => a.textContent?.trim())).toEqual(['Alagon family', 'Ramasola family']);
    expect(links.map((a) => a.getAttribute('href'))).toEqual(['/trees/t1', '/trees/t2']);
    expect(links.map((a) => a.getAttribute('aria-current'))).toEqual([null, 'page']);
    expect(root.querySelector('nav[aria-label="Breadcrumb"]')?.textContent).toContain('Ramasola family');
  });

  it('asks for the trees once, however many pages are opened', async () => {
    const fixture = TestBed.createComponent(App);
    await openTree('/trees/t1', fixture);
    (await pendingRequest(http, '/api/trees')).flush([{ id: 't1', name: 'Alagon family', version: 1 }]);
    await signedIn(TestBed.inject(Router).navigateByUrl('/trees/t1/persons/p1'), fixture);
    http.expectNone('/api/trees');
  });

  it('does not say there are no trees when they could not be loaded, and still names the trail', async () => {
    const fixture = TestBed.createComponent(App);
    const root = await openTree('/trees/t1', fixture);
    expect(root.querySelector('nav[aria-label="Breadcrumb"] [hlmSkeleton]')).toBeTruthy();
    (await pendingRequest(http, '/api/trees')).flush(null, { status: 500, statusText: 'Server Error' });
    await fixture.whenStable();
    fixture.detectChanges();

    expect(root.querySelector('hlm-sidebar')?.textContent).not.toContain('No trees yet.');
    const trail = root.querySelector('nav[aria-label="Breadcrumb"]')!;
    expect(trail.querySelector('[hlmSkeleton]')).toBeNull();
    expect(trail.textContent).toContain('Tree');
  });

  it('leads from a pedigree back to the person and the tree, and says when the person is not found', async () => {
    const fixture = TestBed.createComponent(App);
    const root = await openTree('/trees/t1/persons/p1/pedigree', fixture);
    (await pendingRequest(http, '/api/trees')).flush([{ id: 't1', name: 'Alagon family', version: 1 }]);
    (await pendingRequest(http, '/api/trees/t1/persons/p1/pedigree')).flush({
      rootPersonId: 'p1',
      slots: [{ number: 1, personId: 'p1', sex: 'male', moreParents: 0, untrusted: { nameAsWritten: 'Antonio Alagon' } }],
    });
    await fixture.whenStable();
    fixture.detectChanges();

    const trail = root.querySelector('nav[aria-label="Breadcrumb"]')!;
    expect(Array.from(trail.querySelectorAll('a')).map((a) => [a.textContent?.trim(), a.getAttribute('href')])).toEqual([
      ['Alagon family', '/trees/t1'],
      ['Antonio Alagon', '/trees/t1/persons/p1'],
    ]);
    expect(trail.textContent).toContain('Pedigree');

    await signedIn(TestBed.inject(Router).navigateByUrl('/trees/t1/persons/gone'), fixture);
    (await pendingRequest(http, '/api/trees/t1/persons/gone')).flush(
      { code: 'person_not_found', message: 'x' },
      { status: 404, statusText: 'Not Found' },
    );
    await fixture.whenStable();
    fixture.detectChanges();
    expect(trail.querySelector('[hlmSkeleton]')).toBeNull();
    expect(trail.textContent).toContain('Not found');
  });

  it('says when signing out failed, outside the sidebar', async () => {
    const fixture = TestBed.createComponent(App);
    const root = await openTree('/trees/t1', fixture);
    (await menuItem(root, fixture, 'Sign out'))!.click();
    (await pendingRequest(http, '/api/auth/logout')).flush(null, { status: 500, statusText: 'Server Error' });
    await fixture.whenStable();
    fixture.detectChanges();

    const alert = root.querySelector('main [role="alert"]');
    expect(alert?.textContent).toContain('Could not sign out. Try again.');
    expect(root.querySelector('hlm-sidebar [role="alert"]')).toBeNull();
    expect(TestBed.inject(Router).url).toBe('/trees/t1');
  });

  it('drops the failed sign-out message when another page is opened', async () => {
    const fixture = TestBed.createComponent(App);
    const root = await openTree('/trees/t1', fixture);
    (await menuItem(root, fixture, 'Sign out'))!.click();
    (await pendingRequest(http, '/api/auth/logout')).flush(null, { status: 500, statusText: 'Server Error' });
    await fixture.whenStable();
    fixture.detectChanges();
    expect(root.querySelector('main [role="alert"]')).toBeTruthy();

    await signedIn(TestBed.inject(Router).navigateByUrl('/trees/t1/persons/p1'), fixture);
    expect(root.querySelector('main [role="alert"]')).toBeNull();
  });

  it('says in the trail when the page could not be loaded', async () => {
    const fixture = TestBed.createComponent(App);
    const root = await openTree('/trees/t1/persons/p1', fixture);
    (await pendingRequest(http, '/api/trees/t1/persons/p1')).flush('down', { status: 500, statusText: 'Server Error' });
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

  it('offers the theme and signing out in the user menu', async () => {
    const fixture = TestBed.createComponent(App);
    const root = await openTree('/trees/t1', fixture);
    expect(await menuItem(root, fixture, 'Theme')).toBeTruthy();
    expect(await menuItem(root, fixture, 'Sign out')).toBeTruthy();
  });

  it('signs out with a POST and stays signed out', async () => {
    const fixture = TestBed.createComponent(App);
    const harness = await RouterTestingHarness.create();
    const navigation = harness.navigateByUrl('/trees/t1');
    (await pendingRequest(http, '/api/auth/me')).flush({ userId: 'u1', userName: 'owner' });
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

    await vi.waitFor(() => expect(TestBed.inject(Router).url).toBe('/signed-out'));
    await fixture.whenStable();
    fixture.detectChanges();
    const signIn = Array.from(document.body.querySelectorAll('a')).find(
      (a) => a.textContent?.trim() === 'Sign in',
    );
    expect(signIn).toBeTruthy();
    expect(signIn?.hasAttribute('hlmBtn')).toBe(true);
    http.expectNone('/api/auth/me');
    expect(assign).not.toHaveBeenCalled();
  });

  it("offers the tree's search box on a tree page and not on the tree list", async () => {
    const fixture = TestBed.createComponent(App);
    const root = await openTree('/trees/t1', fixture);
    const input = root.querySelector('header input[type="search"]');
    expect(input).toBeTruthy();
    expect(input?.hasAttribute('hlmInput')).toBe(true);

    await signedIn(TestBed.inject(Router).navigateByUrl('/'), fixture);
    expect(root.querySelector('header input[type="search"]')).toBeNull();
  });

  it('keeps the page in a centred column', async () => {
    const fixture = TestBed.createComponent(App);
    await fixture.whenStable();
    const column = (fixture.nativeElement as HTMLElement).querySelector('main > div');
    expect(column?.classList.contains('mx-auto')).toBe(true);
  });
});
