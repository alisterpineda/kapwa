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

  it('draws Sign out as a SpartanNG button', async () => {
    const fixture = TestBed.createComponent(App);
    const root = await openTree('/trees/t1', fixture);

    const button = Array.from(root.querySelectorAll('button')).find(
      (b) => b.textContent?.trim() === 'Sign out',
    );
    expect(button?.hasAttribute('hlmBtn')).toBe(true);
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
    const button = Array.from(root.querySelectorAll('button')).find(
      (b) => b.textContent?.trim() === 'Sign out',
    );
    expect(button).toBeTruthy();
    button!.click();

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
    const main = (fixture.nativeElement as HTMLElement).querySelector('main');
    expect(main?.classList.contains('mx-auto')).toBe(true);
  });
});
