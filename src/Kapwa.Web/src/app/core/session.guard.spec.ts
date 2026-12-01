import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { BrowserLocation } from './browser-location';
import { returnTarget, sessionGuard } from './session.guard';
import { pendingRequest } from '../testing/http';

@Component({ template: '<p>secret page</p>' })
class SecretPage {}

class FakeLocation {
  assign = vi.fn<(url: string) => void>();
  href() {
    return 'http://localhost:4200/trees/t1/persons/p1?x=1#fact-f1';
  }
  path() {
    return '/trees/t1/persons/p1?x=1#fact-f1';
  }
}

describe('sessionGuard', () => {
  let location: FakeLocation;
  let http: HttpTestingController;

  beforeEach(() => {
    location = new FakeLocation();
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([{ path: 'secret', component: SecretPage, canActivate: [sessionGuard] }]),
        { provide: BrowserLocation, useValue: location },
      ],
    });
    http = TestBed.inject(HttpTestingController);
  });

  it('sends a visitor with no session to sign in, with the page as the return URL', async () => {
    const harness = await RouterTestingHarness.create();
    const navigation = harness.navigateByUrl('/secret');
    (await pendingRequest(http, '/api/auth/me')).flush(null, { status: 401, statusText: 'Unauthorized' });
    await navigation;

    expect(location.assign).toHaveBeenCalledTimes(1);
    expect(location.assign).toHaveBeenCalledWith(
      '/api/auth/login?returnUrl=' + encodeURIComponent(location.href()),
    );
    expect(harness.routeNativeElement?.textContent ?? '').not.toContain('secret page');
  });

  it('lets a signed-in visitor through', async () => {
    const harness = await RouterTestingHarness.create();
    const navigation = harness.navigateByUrl('/secret');
    (await pendingRequest(http, '/api/auth/me')).flush({ userId: 'u1', userName: 'owner' });
    await navigation;

    expect(location.assign).not.toHaveBeenCalled();
    expect(harness.routeNativeElement?.textContent).toContain('secret page');
  });

  it('returns the absolute URL in dev mode and the local path otherwise', () => {
    expect(returnTarget(location, true)).toBe(location.href());
    expect(returnTarget(location, false)).toBe('/trees/t1/persons/p1?x=1#fact-f1');
  });
});
