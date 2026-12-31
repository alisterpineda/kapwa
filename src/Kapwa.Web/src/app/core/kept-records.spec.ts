import '../testing/layout';
import { ApplicationRef } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { firstValueFrom } from 'rxjs';
import { vi } from 'vitest';
import { PersonPage } from '../persons/person.page';
import { noContent } from '../testing/dialog';
import { openRequest, pendingRequest } from '../testing/http';
import { answerPins, namedRecord } from '../testing/kept-records';
import { personView } from '../testing/person';
import { sharedPassword } from '../testing/session';
import { KeptRecords } from './kept-records';
import { AskedRecordView } from './models';
import { SessionService, SessionUser } from './session.service';
import { Toasts } from './toasts';

const first = '11111111-1111-4111-8111-111111111111';
const second = '22222222-2222-4222-8222-222222222222';
const account: SessionUser = { userId: 'u1', userName: 'ana', role: 'editor' };
const idOf = (n: number) => `00000000-0000-4000-8000-${String(n).padStart(12, '0')}`;

describe('KeptRecords', () => {
  let http: HttpTestingController;

  /** Starts the app afresh, as a reload does, with this browser's storage as it is. */
  function start(user: SessionUser | null): KeptRecords {
    TestBed.resetTestingModule();
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([{ path: 'persons/:personId', component: PersonPage }])],
    });
    http = TestBed.inject(HttpTestingController);
    TestBed.inject(SessionService).user.set(user);
    return TestBed.inject(KeptRecords);
  }

  beforeEach(() => localStorage.clear());

  afterEach(() => {
    vi.restoreAllMocks();
    localStorage.clear();
  });

  const settled = () => TestBed.inject(ApplicationRef).whenStable();
  const stored = (key: string) => JSON.parse(localStorage.getItem(key) ?? 'null') as { type: string; id: string }[] | null;
  const isNaming = (r: { url: string }) => r.url === '/api/home/records';
  const asked = (type: AskedRecordView['type'], id: string, title: string, from = [id]): AskedRecordView => ({ ...namedRecord(type, id, title), from });

  /** Opens a person, has the page read them again after a change to their name, and opens a second person. */
  async function openTwo(): Promise<void> {
    const harness = await RouterTestingHarness.create();
    for (const id of [first, second]) {
      const opened = harness.navigateByUrl(`/persons/${id}`);
      (await pendingRequest(http, `/api/persons/${id}`)).flush(personView(id, 'Edith Pell'));
      await opened;
      await harness.fixture.whenStable();
      harness.detectChanges();
      (harness.routeDebugElement!.componentInstance as unknown as { again: { next(): void } }).again.next();
      (await pendingRequest(http, `/api/persons/${id}`)).flush(personView(id, 'Edith Pell'));
      await harness.fixture.whenStable();
      harness.detectChanges();
    }
  }

  it('remembers each record opened once', async () => {
    start(account);
    await openTwo();
    const posts = http.match({ method: 'POST', url: '/api/preferences/recent' });
    expect(posts.map((post) => post.request.body)).toEqual([
      { type: 'person', id: first },
      { type: 'person', id: second },
    ]);
    expect(localStorage.length).toBe(0);

    start(sharedPassword);
    await openTwo();
    http.expectNone('/api/preferences/recent');
    expect(stored('kapwa.recent')!.map(({ type, id }) => [type, id])).toEqual([
      ['person', second],
      ['person', first],
    ]);
  });

  it('pins and unpins the person kept for one merged, in the browser of a shared password', async () => {
    localStorage.setItem('kapwa.pins', JSON.stringify([{ type: 'person', id: first }, { type: 'person', id: second }]));
    const kept = start(sharedPassword);
    const loaded = firstValueFrom(kept.loadPins());
    const naming = await openRequest(http, isNaming);
    expect(naming.request.params.getAll('record')).toEqual([`person:${first}`, `person:${second}`]);
    naming.flush({ records: [asked('person', second, 'Henry James Venthorpe', [first, second])] });
    expect((await loaded).map((record) => record.id)).toEqual([second]);
    expect(kept.isPinned('person', second)).toBe(true);
    expect(kept.isPinned('person', first)).toBe(false);

    // Someone merged since that read, who is kept here under their own ID.
    localStorage.setItem('kapwa.pins', JSON.stringify([{ type: 'person', id: second }, { type: 'person', id: idOf(3) }]));
    kept.unpin('person', second);
    expect(kept.isPinned('person', second)).toBe(false);
    (await openRequest(http, isNaming)).flush({ records: [asked('person', second, 'Henry James Venthorpe', [second, idOf(3)])] });
    await settled();
    expect(kept.isPinned('person', second)).toBe(false);
    expect(localStorage.getItem('kapwa.pins')).toBeNull();
    http.expectNone((r) => r.url.startsWith('/api/preferences'));
  });

  it("answers a shared password's opened records with when each was, whichever ID it was opened under", async () => {
    localStorage.setItem(
      'kapwa.recent',
      JSON.stringify([
        { type: 'person', id: first, openedAt: '2026-12-30T10:00:00.000Z' },
        { type: 'memo', id: idOf(1), openedAt: '2026-12-29T10:00:00.000Z' },
        { type: 'person', id: second, openedAt: '2026-12-28T10:00:00.000Z' },
      ]),
    );
    const loaded = firstValueFrom(start(sharedPassword).recent());
    (await openRequest(http, isNaming)).flush({ records: [asked('person', second, 'Henry', [first, second])] });
    expect(await loaded).toEqual([{ ...namedRecord('person', second, 'Henry'), openedAt: '2026-12-30T10:00:00.000Z' }]);
    // The memo may only be hidden for now, so it stays.
    expect(stored('kapwa.recent')).toEqual([
      { type: 'person', id: second, openedAt: '2026-12-30T10:00:00.000Z' },
      { type: 'memo', id: idOf(1), openedAt: '2026-12-29T10:00:00.000Z' },
    ]);
  });

  it('keeps as many records in the browser as an account does', async () => {
    const kept = start(sharedPassword);
    const failed = vi.spyOn(TestBed.inject(Toasts), 'error').mockImplementation(() => undefined);
    for (let n = 1; n <= 21; n++) {
      kept.opened('place', idOf(n));
    }
    expect(stored('kapwa.recent')!.map((record) => record.id)).toEqual(Array.from({ length: 20 }, (_, i) => idOf(21 - i)));

    for (let n = 1; n <= 50; n++) {
      kept.pin('place', idOf(n));
    }
    expect(failed).not.toHaveBeenCalled();
    kept.pin('place', idOf(51));
    expect(failed).toHaveBeenCalledExactlyOnceWith(
      'Could not pin the record',
      'You have 50 pins, the most there can be. Unpin a record to pin another.',
    );
    expect(kept.isPinned('place', idOf(51))).toBe(false);
    expect(stored('kapwa.pins')!.length).toBe(50);

    // One that is no longer there for the reader leaves room.
    const loaded = firstValueFrom(kept.loadPins());
    (await openRequest(http, isNaming)).flush({
      records: Array.from({ length: 49 }, (_, i) => asked('place', idOf(50 - i), `Ashmere ${50 - i}`)),
    });
    await loaded;
    kept.pin('place', idOf(51));
    expect(failed).toHaveBeenCalledTimes(1);
    expect(stored('kapwa.pins')!.map((record) => record.id)).toEqual(Array.from({ length: 50 }, (_, i) => idOf(51 - i)));
  });

  it('reads anything malformed in the browser as nothing kept', async () => {
    for (const text of ['[', 'null', '7', '{}', '[null]', '[{"type":"person"}]', `[{"type":"fact","id":"${first}"}]`, '[{"type":"person","id":"x"}]']) {
      localStorage.setItem('kapwa.pins', text);
      localStorage.setItem('kapwa.recent', text);
      const kept = start(sharedPassword);
      expect(await firstValueFrom(kept.loadPins()), text).toEqual([]);
      expect(await firstValueFrom(kept.recent()), text).toEqual([]);
      http.expectNone(isNaming);
    }
  });

  it('says so when the browser did not keep a pin', async () => {
    const kept = start(sharedPassword);
    const failed = vi.spyOn(TestBed.inject(Toasts), 'error').mockImplementation(() => undefined);
    vi.spyOn(Storage.prototype, 'setItem').mockImplementation(() => {
      throw new Error('full');
    });
    kept.pin('person', first);
    expect(kept.isPinned('person', first)).toBe(false);
    expect(failed).toHaveBeenCalledExactlyOnceWith('Could not pin the record', 'This browser did not keep it. Check that it lets this site store data.');
  });

  it('holds what was changed over an answer from before it, and reads the pins afresh for another user', async () => {
    const kept = start(account);
    kept.readPins();
    kept.readPins();
    kept.pin('person', first);
    expect(kept.isPinned('person', first)).toBe(true);
    // The change waits for the read, so that the answer cannot be from after it.
    http.expectNone({ method: 'PUT', url: `/api/preferences/pins/person/${first}` });
    await answerPins(http, [namedRecord('person', second, 'Henry')]);
    expect(kept.isPinned('person', first)).toBe(true);
    http.expectOne({ method: 'PUT', url: `/api/preferences/pins/person/${first}` }).flush(null, noContent);
    expect(kept.pins()!.map((record) => record.id)).toEqual([first, second]);

    TestBed.inject(SessionService).user.set({ ...account, userId: 'u2' });
    expect(kept.pins()).toBeNull();
    expect(kept.isPinned('person', first)).toBe(false);
    kept.readPins();
    await answerPins(http);
    expect(kept.pins()).toEqual([]);
  });

  it('does nothing with no session', async () => {
    const kept = start(null);
    kept.opened('person', first);
    kept.pin('person', first);
    kept.readPins();
    expect(await firstValueFrom(kept.loadPins())).toEqual([]);
    expect(await firstValueFrom(kept.recent())).toEqual([]);
    expect(kept.isPinned('person', first)).toBe(false);
    http.expectNone(() => true);
    expect(localStorage.length).toBe(0);
  });
});
