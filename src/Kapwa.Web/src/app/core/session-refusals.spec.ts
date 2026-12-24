import { Dialog } from '@angular/cdk/dialog';
import { Component, inject, signal } from '@angular/core';
import { HttpClient, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { pendingRequest } from '../testing/http';
import { BrowserLocation } from './browser-location';
import { ListFailed } from './list-failed';
import { LoadFailed } from './load-failed';
import { adminGuard, readGuard } from './session.guard';
import { sessionRefusals } from './session-refusals';
import { Role, SessionService } from './session.service';
import { WaitingPage } from './waiting.page';

@Component({ template: '<p>start page</p>' })
class StartPage {}

/** A page of two parts, each of which says so when it could not be loaded. */
@Component({
  imports: [ListFailed, LoadFailed],
  template: `
    @if (failed().includes('/api/one')) {
      <app-load-failed />
    }
    @if (failed().includes('/api/two')) {
      <app-list-failed what="the list" />
    }
  `,
})
class ReadingPage {
  protected readonly failed = signal<string[]>([]);

  constructor() {
    const http = inject(HttpClient);
    for (const url of ['/api/one', '/api/two']) {
      http.get(url).subscribe({ error: () => this.failed.update((all) => [...all, url]) });
    }
  }
}

describe('sessionRefusals', () => {
  const assign = vi.fn<(url: string) => void>();
  const page = 'http://localhost:4200/places';
  let http: HttpTestingController;
  let harness: RouterTestingHarness;

  beforeEach(async () => {
    assign.mockReset();
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(withInterceptors([sessionRefusals])),
        provideHttpClientTesting(),
        provideRouter([
          { path: '', pathMatch: 'full', component: StartPage, canActivate: [readGuard] },
          { path: 'places', component: ReadingPage, canActivate: [readGuard] },
          { path: 'admin', component: ReadingPage, canActivate: [adminGuard] },
          { path: 'waiting', component: WaitingPage },
        ]),
        { provide: BrowserLocation, useValue: { assign, href: () => page, path: () => '/places' } },
      ],
    });
    http = TestBed.inject(HttpTestingController);
    harness = await RouterTestingHarness.create();
  });

  const user = (role: Role) => ({ userId: 'u1', userName: 'ana', role });
  const url = () => TestBed.inject(Router).url;

  /** Goes to `target` as someone the server says has `role`. */
  async function openAs(role: Role, target: string): Promise<void> {
    const navigation = harness.navigateByUrl(target);
    (await pendingRequest(http, '/api/auth/me')).flush(user(role));
    await navigation;
  }

  /** Refuses what the page asked for as it opened. */
  function refuseReads(status: 401 | 403): void {
    for (const read of ['/api/one', '/api/two']) {
      http.expectOne(read).flush(null, { status, statusText: 'Refused' });
    }
    harness.detectChanges();
  }

  /** Answers the session check the way the server does once the session has ended, with public access as given. */
  async function answerNoSession(publicAccess: boolean): Promise<void> {
    (await pendingRequest(http, '/api/auth/me')).flush(null, { status: 401, statusText: 'Unauthorized' });
    (await pendingRequest(http, '/api/access')).flush({ publicAccess });
  }

  it('sends the user to sign in, once, when the reads of a page find the session ended', async () => {
    await openAs('viewer', '/places');
    refuseReads(401);
    await answerNoSession(false);
    await vi.waitFor(() => expect(assign).toHaveBeenCalledExactlyOnceWith('/api/auth/login?returnUrl=' + encodeURIComponent(page)));
    http.expectNone('/api/auth/me');
  });

  it("sends a user whose role was lowered from an admin's page to the start page", async () => {
    await openAs('admin', '/admin');
    refuseReads(403);
    (await pendingRequest(http, '/api/auth/me')).flush(user('viewer'));
    await vi.waitFor(() => expect(url()).toBe('/'));
    expect(TestBed.inject(SessionService).isAdmin()).toBe(false);
    expect(assign).not.toHaveBeenCalled();
  });

  it('sends a user whose role was taken away to wait for access', async () => {
    await openAs('viewer', '/places');
    refuseReads(403);
    (await pendingRequest(http, '/api/auth/me')).flush(user('none'));
    (await pendingRequest(http, '/api/access')).flush({ publicAccess: false });
    await vi.waitFor(() => expect(url()).toBe('/waiting'));
  });

  it('leaves a page the user may still see open, and asks no more', async () => {
    await openAs('admin', '/places');
    refuseReads(403);
    (await pendingRequest(http, '/api/auth/me')).flush(user('viewer'));
    await vi.waitFor(() => expect(TestBed.inject(SessionService).remembered).toBe(true));
    expect(url()).toBe('/places');
    http.expectNone('/api/auth/me');
  });

  /** Checks that nothing asked yet who the user is, and that the next page opened does. */
  async function asksOnlyLater(): Promise<void> {
    await harness.fixture.whenStable();
    http.expectNone('/api/auth/me');
    expect(TestBed.inject(SessionService).canEdit()).toBe(true);

    void harness.navigateByUrl('/');
    await answerNoSession(false);
    await vi.waitFor(() => expect(assign).toHaveBeenCalledOnce());
  }

  it.each(['GET', 'POST'])('leaves a page that is drawn alone when a %s it makes later is refused', async (method) => {
    await openAs('editor', '/places');
    TestBed.inject(HttpClient).request(method, '/api/later').subscribe({ error: () => undefined });
    http.expectOne('/api/later').flush(null, { status: 401, statusText: 'Unauthorized' });
    harness.detectChanges();
    await asksOnlyLater();
  });

  it('leaves a page that could not be loaded alone while a dialog is open over it', async () => {
    await openAs('editor', '/places');
    const dialog = TestBed.inject(Dialog).open(StartPage);
    refuseReads(401);
    await asksOnlyLater();
    dialog.close();
  });

  it('lets the user go on to a page they had already asked for', async () => {
    let arrive!: () => void;
    const loaded = new Promise<void>((resolve) => (arrive = resolve));
    const router = TestBed.inject(Router);
    router.resetConfig([...router.config, { path: 'late', canActivate: [readGuard], loadComponent: () => loaded.then(() => StartPage) }]);
    await openAs('admin', '/admin');
    const going = harness.navigateByUrl('/late');
    refuseReads(403);
    (await pendingRequest(http, '/api/auth/me')).flush(user('viewer'));
    await vi.waitFor(() => expect(TestBed.inject(SessionService).isAdmin()).toBe(false));
    await new Promise((resolve) => setTimeout(resolve, 10));
    arrive();
    await going;
    expect(url()).toBe('/late');
  });

  it('keeps what it remembers when a request fails for another reason', async () => {
    await openAs('viewer', '/places');
    http.expectOne('/api/one').flush(null, { status: 500, statusText: 'Server Error' });
    http.expectOne('/api/two').flush(null, { status: 404, statusText: 'Not Found' });
    harness.detectChanges();
    await harness.navigateByUrl('/');
    expect(url()).toBe('/');
    http.expectNone('/api/auth/me');
  });
});
