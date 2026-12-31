import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { firstValueFrom } from 'rxjs';
import { vi } from 'vitest';
import { writeMessage } from '../core/edit.service';
import { SessionService, SessionUser } from '../core/session.service';
import { noContent } from '../testing/dialog';
import { sharedPassword, signInAs } from '../testing/session';
import { HomeLayouts } from './home-layouts';
import { StoredLayout } from './widgets';

const own: StoredLayout = { template: null, widgets: [{ key: 'surnames', width: 2 }, { key: 'recent-people', width: 1 }] };
const nothing: StoredLayout = { template: null, widgets: null };

describe('HomeLayouts', () => {
  let http: HttpTestingController;

  /** Starts the app afresh, as a reload does, with this browser's storage as it is. */
  function start(user: SessionUser | null): HomeLayouts {
    TestBed.resetTestingModule();
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
    TestBed.inject(SessionService).user.set(user);
    return TestBed.inject(HomeLayouts);
  }

  beforeEach(() => localStorage.clear());

  afterEach(() => {
    vi.restoreAllMocks();
    localStorage.clear();
  });

  it("keeps an account's layout on the server and a shared password's in the browser", async () => {
    const account = start(null);
    signInAs('viewer');
    const loaded = firstValueFrom(account.load());
    http.expectOne({ method: 'GET', url: '/api/preferences/home' }).flush(own);
    expect(await loaded).toEqual(own);
    const saved = firstValueFrom(account.save(own));
    const put = http.expectOne({ method: 'PUT', url: '/api/preferences/home' });
    expect(put.request.body).toEqual(own);
    put.flush(null, noContent);
    await saved;
    expect(localStorage.length).toBe(0);

    const shared = start(sharedPassword);
    expect(await firstValueFrom(shared.load())).toEqual(nothing);
    await firstValueFrom(shared.save(own));
    expect(await firstValueFrom(start(sharedPassword).load())).toEqual(own);
    const template: StoredLayout = { template: 'research', widgets: null };
    await firstValueFrom(start(sharedPassword).save(template));
    expect(await firstValueFrom(start(sharedPassword).load())).toEqual(template);
    http.expectNone(() => true);
  });

  it('reads anything malformed in the browser as no layout', async () => {
    for (const kept of [
      '{"template":',
      'null',
      '7',
      '{"template":"other","widgets":null}',
      '{"template":null,"widgets":[{"key":"surnames","width":4}]}',
      '{"template":null,"widgets":[{"key":"surnames","width":1},{"key":"surnames","width":2}]}',
      '{"template":null,"widgets":[null]}',
      '{"template":null,"widgets":{}}',
      '{"template":"family","widgets":[]}',
    ]) {
      localStorage.setItem('kapwa.home', kept);
      expect(await firstValueFrom(start(sharedPassword).load()), kept).toEqual(nothing);
    }
  });

  it('fails a save the browser did not keep, and says so', async () => {
    const shared = start(sharedPassword);
    vi.spyOn(Storage.prototype, 'setItem').mockImplementation(() => {
      throw new Error('full');
    });
    const error = await firstValueFrom(shared.save(own)).catch((e: unknown) => e);
    expect(writeMessage(error)).toBe('This browser did not keep your layout. Check that it lets this site store data.');
  });

  it('asks nothing for someone with no session', async () => {
    localStorage.setItem('kapwa.home', JSON.stringify(own));
    expect(await firstValueFrom(start(null).load())).toEqual(nothing);
    http.expectNone(() => true);
  });
});
