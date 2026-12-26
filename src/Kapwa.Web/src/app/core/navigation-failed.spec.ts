import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Router } from '@angular/router';
import { appConfig } from '../app.config';
import { pendingRequest } from '../testing/http';
import { provideFakeLiveHub } from '../testing/live-hub';
import { AppUpdate } from './app-update';
import { Toasts } from './toasts';

describe('a page that cannot be opened', () => {
  let http: HttpTestingController;
  let shown: ReturnType<typeof vi.spyOn>;

  /** Opens a page whose code is not on the server, in the app as it is configured. */
  async function openMissingPage(): Promise<void> {
    TestBed.configureTestingModule({
      providers: [...appConfig.providers, provideHttpClient(), provideHttpClientTesting(), provideFakeLiveHub()],
    });
    http = TestBed.inject(HttpTestingController);
    shown = vi.spyOn(TestBed.inject(Toasts), 'error').mockImplementation(() => undefined);
    const router = TestBed.inject(Router);
    router.resetConfig([{ path: 'gone', loadComponent: () => Promise.reject(new TypeError('Failed to fetch dynamically imported module')) }]);
    await expect(router.navigateByUrl('/gone')).rejects.toThrow('Failed to fetch');
  }

  afterEach(() => vi.restoreAllMocks());

  it('says to reload, and shows the update notice, when a newer build is served', async () => {
    await openMissingPage();
    (await pendingRequest(http, '/')).flush('<html><head><script src="main-BBBB.js" type="module"></script></head></html>');

    await vi.waitFor(() =>
      expect(shown).toHaveBeenCalledExactlyOnceWith('Could not open the page', 'Kapwa has been updated. Reload to get the latest version.'),
    );
    expect(TestBed.inject(AppUpdate).available()).toBe(true);
  });

  it('says to try again, or to reload, when no newer build is served', async () => {
    await openMissingPage();
    (await pendingRequest(http, '/')).flush('<html><head></head></html>');

    await vi.waitFor(() => expect(shown).toHaveBeenCalledExactlyOnceWith('Could not open the page', 'Try again, or reload the page if it still does not open.'));
  });

  it('says to try again, or to reload, when the server does not answer', async () => {
    await openMissingPage();
    (await pendingRequest(http, '/')).error(new ProgressEvent('error'));

    await vi.waitFor(() => expect(shown).toHaveBeenCalledExactlyOnceWith('Could not open the page', 'Try again, or reload the page if it still does not open.'));
    expect(TestBed.inject(AppUpdate).available()).toBe(false);
  });
});
