import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter, Router } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { BrowserLocation } from './browser-location';
import { editGuard, readGuard, returnTarget } from './session.guard';
import { SessionService } from './session.service';
import { WaitingPage } from './waiting.page';
import { pendingRequest } from '../testing/http';

@Component({ template: '<p>start page</p>' })
class StartPage {}

@Component({ template: '<p>places page</p>' })
class PlacesPage {}

@Component({ template: '<p>new citation page</p>' })
class NewCitationPage {}

class FakeLocation {
  assign = vi.fn<(url: string) => void>();
  href() {
    return 'http://localhost:4200/persons/p1?x=1#fact-f1';
  }
  path() {
    return '/persons/p1?x=1#fact-f1';
  }
}

describe('readGuard and editGuard', () => {
  let location: FakeLocation;
  let http: HttpTestingController;
  let harness: RouterTestingHarness | undefined;
  const signInUrl = () => '/api/auth/login?returnUrl=' + encodeURIComponent(location.href());

  beforeEach(() => {
    location = new FakeLocation();
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([
          { path: '', pathMatch: 'full', component: StartPage, canActivate: [readGuard] },
          { path: 'places', component: PlacesPage, canActivate: [readGuard] },
          { path: 'citations/new', component: NewCitationPage, canActivate: [editGuard] },
          { path: 'waiting', component: WaitingPage },
        ]),
        { provide: BrowserLocation, useValue: location },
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

  /** Opens `url` with no session, for a page that someone with no session may not open, which leaves for sign-in and never ends the navigation. */
  async function sentToSignIn(url: string, publicAccess: boolean): Promise<RouterTestingHarness> {
    harness ??= await RouterTestingHarness.create();
    TestBed.inject(SessionService).forget();
    void harness.navigateByUrl(url);
    (await pendingRequest(http, '/api/auth/me')).flush(null, { status: 401, statusText: 'Unauthorized' });
    (await pendingRequest(http, '/api/access')).flush({ publicAccess });
    await vi.waitFor(() => expect(location.assign).toHaveBeenCalled());
    return harness;
  }

  it('lets someone with no session read while public access is on and sends a user with no role to the waiting page while it is off', async () => {
    const publicWhileOff = await sentToSignIn('/places', false);
    expect(location.assign).toHaveBeenCalledTimes(1);
    expect(location.assign).toHaveBeenCalledWith(signInUrl());
    expect(publicWhileOff.routeNativeElement?.textContent ?? '').not.toContain('places page');
    location.assign.mockReset();

    const publicWhileOn = await open('/places', null, true);
    expect(publicWhileOn.routeNativeElement?.textContent).toContain('places page');
    expect(location.assign).not.toHaveBeenCalled();

    const noRole = await open('/', { userId: 'u1', userName: 'owner', role: 'none' }, false);
    expect(TestBed.inject(Router).url).toBe('/waiting');
    expect(noRole.routeNativeElement?.textContent).toContain('waiting for an admin');
    expect(location.assign).not.toHaveBeenCalled();

    const viewerCreating = await open('/citations/new', { userId: 'u2', userName: 'viewer', role: 'viewer' });
    expect(TestBed.inject(Router).url).toBe('/');
    expect(viewerCreating.routeNativeElement?.textContent).toContain('start page');

    await sentToSignIn('/citations/new', true);
    expect(location.assign).toHaveBeenCalledTimes(1);
    expect(location.assign).toHaveBeenCalledWith(signInUrl());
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
    expect(location.assign).not.toHaveBeenCalled();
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
    expect(returnTarget(location, true)).toBe(location.href());
    expect(returnTarget(location, false)).toBe('/persons/p1?x=1#fact-f1');
  });
});
