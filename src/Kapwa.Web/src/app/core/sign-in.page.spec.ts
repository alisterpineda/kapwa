import '../testing/layout';
import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter, Router, withRouterConfig } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { routes } from '../app.routes';
import { dialogDefaults, routerOptions } from './leaving';
import { BrowserLocation } from './browser-location';
import { safeReturnPath } from './session.guard';
import { findButton, typeInto } from '../testing/dialog';
import { pendingRequest } from '../testing/http';
import { provideFakeLiveHub } from '../testing/live-hub';
import { answerNoSession } from '../testing/session';

describe('SignInPage', () => {
  let http: HttpTestingController;
  let harness: RouterTestingHarness;

  beforeEach(async () => {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideFakeLiveHub(),
        provideRouter(routes, withRouterConfig(routerOptions)),
        dialogDefaults,
        // The address the browser is on, which the router in a spec does not move.
        { provide: BrowserLocation, useValue: { href: () => 'http://localhost:4200/' } },
      ],
    });
    http = TestBed.inject(HttpTestingController);
    harness = await RouterTestingHarness.create();
  });

  const page = () => harness.routeNativeElement!;
  const box = () => page().querySelector<HTMLInputElement>('#sign-in-password')!;
  const separator = () => page().querySelector('hlm-field-separator');
  const accountLink = () => page().querySelector<HTMLAnchorElement>('a[href^="/api/auth/login"]');
  /** What a screen reader says of the box after its label. */
  const boxDescription = () =>
    box()
      .getAttribute('aria-describedby')!
      .split(' ')
      .map((id) => document.getElementById(id)!.textContent!.trim());

  async function draw(): Promise<void> {
    await harness.fixture.whenStable();
    harness.fixture.detectChanges();
  }

  /** Answers one session check for someone with no session, saying which ways to sign in there are. */
  const noSession = (sharedPasswords: boolean, accountSignIn: boolean) => answerNoSession(http, { sharedPasswords, accountSignIn });

  /** Opens `url`, which leads to the sign-in page, with no session, saying which ways to sign in there are. */
  async function openSignIn(url: string, sharedPasswords: boolean, accountSignIn: boolean): Promise<void> {
    const navigation = harness.navigateByUrl(url);
    // A page that needs a session asks who the user is, and then the sign-in page does.
    if (!url.startsWith('/sign-in')) {
      await noSession(sharedPasswords, accountSignIn);
    }
    await noSession(sharedPasswords, accountSignIn);
    await navigation;
    await draw();
  }

  async function submit(password: string): Promise<void> {
    typeInto('#sign-in-password', password);
    findButton(page(), 'Sign in')!.click();
    await draw();
  }

  /** Signs in with a password the server takes, answering the session check that follows for a guest. */
  async function signIn(): Promise<void> {
    await submit('five plain words right here');
    (await pendingRequest(http, '/api/auth/shared-password')).flush(null, { status: 204, statusText: 'No Content' });
    (await pendingRequest(http, '/api/auth/me')).flush({
      userId: null,
      userName: null,
      role: 'guest',
      sharedPassword: true,
    });
  }

  const opens = (url: string) => vi.waitFor(() => expect(TestBed.inject(Router).url).toBe(url));

  /** Puts the page in the document, where `typeInto` looks for its box. */
  const attach = () => document.body.appendChild(harness.fixture.nativeElement);

  afterEach(() => harness.fixture.nativeElement.remove());

  it('asks for the password while there is one, and leads to the page first asked for', async () => {
    attach();
    await openSignIn('/places?q=cebu', true, true);
    expect(TestBed.inject(Router).url).toBe('/sign-in?returnUrl=%2Fplaces%3Fq%3Dcebu');
    expect(box().type).toBe('password');
    expect(box().autocomplete).toBe('current-password');
    // While the password is shown, a phone's keyboard must not change what is typed.
    expect(box().getAttribute('autocapitalize')).toBe('off');
    expect(box().getAttribute('autocorrect')).toBe('off');
    expect(boxDescription()).toEqual(['Use the password your family gave you.']);
    expect(separator()).not.toBeNull();
    expect(accountLink()!.textContent!.trim()).toBe('I have my own account');
    expect(accountLink()!.getAttribute('href')).toBe(
      '/api/auth/login?returnUrl=' + encodeURIComponent('http://localhost:4200/places?q=cebu'),
    );

    findButton(page(), 'Show')!.click();
    await draw();
    expect(box().type).toBe('text');
    findButton(page(), 'Hide')!.click();
    await draw();
    expect(box().type).toBe('password');

    await submit('');
    expect(page().textContent).toContain('Enter the password.');
    http.expectNone('/api/auth/shared-password');

    await submit('not it at all');
    const wrong = await pendingRequest(http, '/api/auth/shared-password');
    expect(wrong.request.body).toEqual({ password: 'not it at all' });
    wrong.flush(
      { code: 'wrong_password', message: 'That password is not right.' },
      { status: 400, statusText: 'Bad Request' },
    );
    await draw();
    expect(page().textContent).toContain('That password is not right.');
    expect(page().textContent).not.toContain('Enter the password.');
    expect(box().getAttribute('aria-invalid')).toBe('true');
    expect(boxDescription()).toEqual(['Use the password your family gave you.', 'That password is not right.']);
    expect(TestBed.inject(Router).url).toBe('/sign-in?returnUrl=%2Fplaces%3Fq%3Dcebu');

    await signIn();
    await opens('/places?q=cebu');
  });

  it('offers an account only while there is a provider to sign in with', async () => {
    await openSignIn('/sign-in', true, false);
    expect(box()).not.toBeNull();
    expect(accountLink()).toBeNull();
    expect(separator()).toBeNull();
  });

  it('speaks of signing in, not of saving, when the server gives no reason', async () => {
    attach();
    await openSignIn('/sign-in', true, true);
    const refusal = () => document.getElementById('sign-in-refusal')?.textContent?.trim();

    await submit('five plain words right here');
    (await pendingRequest(http, '/api/auth/shared-password')).flush(null, { status: 500, statusText: 'Server Error' });
    await draw();
    expect(refusal()).toBe(
      'The server ran into a problem while signing you in. Try again, and if it keeps failing, tell whoever gave you the password.',
    );

    await submit('five plain words right here');
    (await pendingRequest(http, '/api/auth/shared-password')).flush(null, { status: 400, statusText: 'Bad Request' });
    await draw();
    expect(refusal()).toBe('Could not sign in. Try again.');
  });

  it('offers an account alone while there is no shared password', async () => {
    await openSignIn('/places?q=cebu', false, true);
    expect(TestBed.inject(Router).url).toBe('/sign-in?returnUrl=%2Fplaces%3Fq%3Dcebu');
    expect(box()).toBeNull();
    expect(separator()).toBeNull();
    const links = [...page().querySelectorAll('a')];
    expect(links.map((link) => link.textContent?.trim())).toEqual(['Sign in with an account']);
    expect(links[0].getAttribute('href')).toBe(
      '/api/auth/login?returnUrl=' + encodeURIComponent('http://localhost:4200/places?q=cebu'),
    );
  });

  it('says that sign-in is not set up when there is no way to sign in', async () => {
    await openSignIn('/sign-in', false, false);
    expect(page().textContent).toContain('Sign-in is not set up on this site.');
    expect(page().querySelector('a')).toBeNull();
    expect(box()).toBeNull();
  });

  it('leads to the page asked for last when it is already open', async () => {
    await openSignIn('/places', false, true);

    const navigation = harness.navigateByUrl('/persons');
    // The sign-in page is already open, so its guard does not ask again.
    await noSession(false, true);
    await navigation;
    await draw();
    expect(TestBed.inject(Router).url).toBe('/sign-in?returnUrl=%2Fpersons');
    expect(accountLink()!.getAttribute('href')).toBe(
      '/api/auth/login?returnUrl=' + encodeURIComponent('http://localhost:4200/persons'),
    );
  });

  it('leads nowhere outside the app', async () => {
    attach();
    await openSignIn('/sign-in?returnUrl=%2F%2Fevil.example', true, true);
    await signIn();
    await opens('/');
  });

  it('leads from the old signed-out address to the sign-in page', async () => {
    const navigation = harness.navigateByUrl('/signed-out');
    // The address redirects, so only the sign-in page's guard asks who the user is.
    await noSession(true, true);
    await navigation;
    await draw();
    expect(TestBed.inject(Router).url).toBe('/sign-in');
    expect(page().querySelector('h2')!.textContent!.trim()).toBe('Sign in');
    expect(page().textContent).not.toContain('You are signed out');
  });

  it('takes a return address only when it is a page of the app', () => {
    for (const outside of [null, '', 'places', 'https://evil.example', '//evil.example', '/\\evil.example', '/\t/evil.example']) {
      expect(safeReturnPath(outside)).toBe('/');
    }
    for (const deadEnd of ['/sign-in?returnUrl=%2Fplaces', '/signed-out', '/waiting#top']) {
      expect(safeReturnPath(deadEnd)).toBe('/');
    }
    for (const inside of ['/', '/places?q=cebu', '/persons/p1?from=%2Fwaiting#fact-f1', '/waiting-list']) {
      expect(safeReturnPath(inside)).toBe(inside);
    }
  });

  it('does not lead back to the old signed-out address', async () => {
    attach();
    await openSignIn('/sign-in?returnUrl=%2Fsigned-out%3Fx%3D1', true, true);
    await signIn();
    await opens('/');
  });

  it('takes another try when the session did not open the page after all', async () => {
    attach();
    await openSignIn('/sign-in?returnUrl=%2Fplaces', true, true);
    await submit('five plain words right here');
    expect(findButton(page(), 'Sign in')!.disabled).toBe(true);
    (await pendingRequest(http, '/api/auth/shared-password')).flush(null, { status: 204, statusText: 'No Content' });
    // The browser kept no cookie, so the server still sees no session.
    await noSession(true, true);
    await vi.waitFor(async () => {
      await draw();
      expect(findButton(page(), 'Sign in')!.disabled).toBe(false);
    });
    expect(TestBed.inject(Router).url).toBe('/sign-in?returnUrl=%2Fplaces');
  });

  it('takes someone who has a session on', async () => {
    const navigation = harness.navigateByUrl('/sign-in?returnUrl=%2Fplaces');
    (await pendingRequest(http, '/api/auth/me')).flush({ userId: 'u1', userName: 'owner', role: 'editor' });
    await navigation;
    await opens('/places');
  });
});
