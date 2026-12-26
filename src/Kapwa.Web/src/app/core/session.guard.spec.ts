import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter, Router } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { editGuard, providerTarget, readGuard } from './session.guard';
import { SessionService } from './session.service';
import { WaitingPage } from './waiting.page';
import { pendingRequest } from '../testing/http';
import { SignInStandInPage } from '../testing/session';

@Component({ template: '<p>start page</p>' })
class StartPage {}

@Component({ template: '<p>places page</p>' })
class PlacesPage {}

@Component({ template: '<p>new citation page</p>' })
class NewCitationPage {}

describe('readGuard and editGuard', () => {
  let http: HttpTestingController;
  let harness: RouterTestingHarness | undefined;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([
          { path: '', pathMatch: 'full', component: StartPage, canActivate: [readGuard] },
          { path: 'places', component: PlacesPage, canActivate: [readGuard] },
          { path: 'citations/new', component: NewCitationPage, canActivate: [editGuard] },
          { path: 'waiting', component: WaitingPage },
          { path: 'sign-in', component: SignInStandInPage },
        ]),
      ],
    });
    http = TestBed.inject(HttpTestingController);
    harness = undefined;
  });

  /**
   * Opens `url` with nothing remembered of the session, answering the session check with `me` (null for no session) and,
   * when asked, the public switch.
   */
  async function open(url: string, me: object | null, publicAccess?: boolean): Promise<RouterTestingHarness> {
    harness ??= await RouterTestingHarness.create();
    TestBed.inject(SessionService).forget();
    const navigation = harness.navigateByUrl(url);
    const session = await pendingRequest(http, '/api/auth/me');
    if (me) {
      session.flush(me);
    } else {
      session.flush(null, { status: 401, statusText: 'Unauthorized' });
    }
    if (publicAccess !== undefined) {
      (await pendingRequest(http, '/api/access')).flush({ publicAccess });
    }
    await navigation;
    await harness.fixture.whenStable();
    return harness;
  }

  const url = () => TestBed.inject(Router).url;

  /** Opens `target` with no session, for a page that someone with no session may not open, which leads to sign-in. */
  async function sentToSignIn(target: string, publicAccess: boolean): Promise<RouterTestingHarness> {
    const harness = await open(target, null, publicAccess);
    expect(url()).toBe('/sign-in?returnUrl=' + encodeURIComponent(target));
    return harness;
  }

  it('lets someone with no session read while public access is on and sends a user with no role to the waiting page while it is off', async () => {
    const publicWhileOff = await sentToSignIn('/places', false);
    expect(publicWhileOff.routeNativeElement?.textContent).not.toContain('places page');

    const publicWhileOn = await open('/places', null, true);
    expect(url()).toBe('/places');
    expect(publicWhileOn.routeNativeElement?.textContent).toContain('places page');

    const noRole = await open('/', { userId: 'u1', userName: 'owner', role: 'none' }, false);
    expect(url()).toBe('/waiting');
    expect(noRole.routeNativeElement?.textContent).toContain('waiting for an admin');

    const viewerCreating = await open('/citations/new', { userId: 'u2', userName: 'viewer', role: 'viewer' });
    expect(url()).toBe('/');
    expect(viewerCreating.routeNativeElement?.textContent).toContain('start page');

    await sentToSignIn('/citations/new', true);
  });

  it('lets a viewer read without asking whether public access is on', async () => {
    const harness = await open('/places', { userId: 'u2', userName: 'viewer', role: 'viewer' });
    http.expectNone('/api/access');
    expect(harness.routeNativeElement?.textContent).toContain('places page');
  });

  it('lets a guest read without asking whether public access is on', async () => {
    const harness = await open('/places', { userId: 'u2', userName: 'guest', role: 'guest' });
    http.expectNone('/api/access');
    expect(harness.routeNativeElement?.textContent).toContain('places page');
  });

  it('lets an editor open a page that creates a record', async () => {
    const harness = await open('/citations/new', { userId: 'u1', userName: 'owner', role: 'editor' });
    expect(harness.routeNativeElement?.textContent).toContain('new citation page');
  });

  it('asks who the user is once, and lets later pages open at once on the answer', async () => {
    const harness = await open('/places', { userId: 'u1', userName: 'owner', role: 'editor' });

    await harness.navigateByUrl('/citations/new');
    expect(harness.routeNativeElement?.textContent).toContain('new citation page');
    await harness.navigateByUrl('/');
    expect(harness.routeNativeElement?.textContent).toContain('start page');
    http.expectNone('/api/auth/me');
  });

  it('asks again before it turns someone away, whose role may have been raised', async () => {
    const harness = await open('/places', { userId: 'u2', userName: 'viewer', role: 'viewer' });

    const creating = harness.navigateByUrl('/citations/new');
    (await pendingRequest(http, '/api/auth/me')).flush({ userId: 'u2', userName: 'viewer', role: 'editor' });
    await creating;
    expect(harness.routeNativeElement?.textContent).toContain('new citation page');
  });

  it('returns the absolute URL in dev mode and the local path otherwise', () => {
    const location = { href: () => 'http://localhost:4200/sign-in?returnUrl=%2Fplaces' };
    const path = '/persons/p1?x=1#fact-f1';
    expect(providerTarget(path, location, true)).toBe('http://localhost:4200/persons/p1?x=1#fact-f1');
    expect(providerTarget(path, location, false)).toBe(path);
  });
});
