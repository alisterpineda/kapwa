import '../testing/layout';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { HlmDialogService } from '@spartan-ng/helm/dialog';
import { Toasts } from '../core/toasts';
import { pendingRequest } from '../testing/http';
import { provideFakeLiveHub } from '../testing/live-hub';
import { answerDiscardQuestion, cancelDialog, clearOverlays, dialogDrawn, dialogGone, hostConfirmations, typeInto } from '../testing/dialog';
import { CreatedInDialog, LOAD_NEW_RECORD_DIALOGS, NewRecords } from './new-records';

@Component({ template: '' })
class Stub {}

describe('NewRecords', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([{ path: ':kind/:id', component: Stub }])],
    });
    http = TestBed.inject(HttpTestingController);
    hostConfirmations();
  });

  afterEach(() => clearOverlays());

  const cases: [CreatedInDialog, string, string, string][] = [
    ['places', 'app-place-dialog', '#place-name', 'Enter a name.'],
    ['sources', 'app-source-dialog', '#source-title', 'Enter a title.'],
    ['repositories', 'app-repository-dialog', '#repository-name', 'Enter a name.'],
  ];

  for (const [kind, dialog, field, blank] of cases) {
    it(`flags a blank field, then creates and opens a record of ${kind}`, async () => {
      TestBed.inject(NewRecords).create(kind);
      await dialogDrawn(dialog);
      const submit = document.body.querySelector<HTMLButtonElement>(`${dialog} button[type="submit"]`)!;

      submit.click();
      TestBed.tick();
      http.expectNone(`/api/${kind}`);
      expect(document.body.querySelector(`${dialog} hlm-field-error`)!.textContent).toContain(blank);
      expect(document.body.querySelector(`${dialog} [hlmAlert]`)).toBeNull();

      typeInto(field, 'Something new');
      submit.click();
      http.expectOne(`/api/${kind}`).flush({ id: 'n1' });
      await vi.waitFor(() => expect(TestBed.inject(Router).url).toBe(`/${kind}/n1`));
    });
  }

  const firstBoxes: [CreatedInDialog, string, string][] = [
    ...cases.map(([kind, dialog, field]): [CreatedInDialog, string, string] => [kind, dialog, field]),
    ['memos', 'app-memo-dialog', '#memo-title'],
  ];

  for (const [kind, dialog, field] of firstBoxes) {
    it(`asks before discarding a new record of ${kind}`, async () => {
      TestBed.inject(NewRecords).create(kind);
      await dialogDrawn(dialog);
      cancelDialog(dialog);
      await dialogGone(dialog);

      TestBed.inject(NewRecords).create(kind);
      await dialogDrawn(dialog);
      typeInto(field, 'Something new');
      cancelDialog(dialog);
      await answerDiscardQuestion('Discard');
      await dialogGone(dialog);
      http.expectNone(`/api/${kind}`);
    });
  }
});

describe('NewRecords while the dialogs load', () => {
  @Component({ template: '<p id="other">Another dialog</p>' })
  class OtherDialog {}

  let http: HttpTestingController;
  let router: Router;
  let shown: ReturnType<typeof vi.spyOn>;
  /** Each time the dialogs' code was asked for, with how it arrives or fails. */
  let loads: { arrive: () => Promise<void>; fail: () => void }[];
  /** Lets the page being opened at /slow/… arrive, once it is asked for. */
  let openSlowPage: (() => void) | undefined;

  const person = 'app-new-person-dialog';
  const place = 'app-place-dialog';
  const drawn = (selector: string) => document.body.querySelectorAll(selector).length;

  /** Gives a dialog that must not open the time in which it would have. */
  const settle = async () => {
    await new Promise((resolve) => setTimeout(resolve, 20));
    TestBed.tick();
  };

  beforeEach(async () => {
    loads = [];
    openSlowPage = undefined;
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideFakeLiveHub(),
        provideRouter([
          { path: 'slow/:id', loadComponent: () => new Promise<typeof Stub>((resolve) => (openSlowPage = () => resolve(Stub))) },
          { path: ':kind', component: Stub },
        ]),
        {
          provide: LOAD_NEW_RECORD_DIALOGS,
          useValue: () =>
            new Promise((resolve, reject) =>
              loads.push({
                arrive: async () => resolve((await import('./new-record-dialogs')).newRecordDialogs),
                fail: () => reject(new TypeError('Failed to fetch dynamically imported module')),
              }),
            ),
        },
      ],
    });
    http = TestBed.inject(HttpTestingController);
    router = TestBed.inject(Router);
    shown = vi.spyOn(TestBed.inject(Toasts), 'error').mockImplementation(() => undefined);
    await router.navigateByUrl('/persons');
  });

  afterEach(() => {
    clearOverlays();
    vi.restoreAllMocks();
  });

  it('opens one dialog, the last asked for, when asked again before the first has opened', async () => {
    const records = TestBed.inject(NewRecords);
    void records.create('persons');
    void records.create('persons');
    void records.create('places');
    await Promise.all(loads.map((load) => load.arrive()));

    await dialogDrawn(place);
    await settle();
    expect(drawn(place)).toBe(1);
    expect(drawn(person)).toBe(0);
  });

  it('opens nothing once the user has gone to another page', async () => {
    void TestBed.inject(NewRecords).create('persons');
    await router.navigateByUrl('/places');
    await loads[0].arrive();

    await settle();
    expect(drawn(person)).toBe(0);
  });

  it('opens nothing while another page is on its way', async () => {
    void TestBed.inject(NewRecords).create('persons');
    const opened = router.navigateByUrl('/slow/1');
    await vi.waitFor(() => expect(openSlowPage).toBeDefined());
    expect(router.url).toBe('/persons');
    await loads[0].arrive();

    await settle();
    expect(drawn(person)).toBe(0);
    openSlowPage!();
    await opened;
    expect(drawn(person)).toBe(0);
  });

  for (const first of ['the dialog', 'the page']) {
    it(`opens when asked for while a page is on its way, with ${first} arriving first`, async () => {
      const opened = router.navigateByUrl('/slow/1');
      await vi.waitFor(() => expect(openSlowPage).toBeDefined());
      void TestBed.inject(NewRecords).create('persons');
      if (first === 'the page') {
        openSlowPage!();
        await opened;
      }
      await loads[0].arrive();

      await dialogDrawn(person);
      openSlowPage!();
      await opened;
      expect(drawn(person)).toBe(1);
    });
  }

  it('opens although the page has changed its own query meanwhile', async () => {
    void TestBed.inject(NewRecords).create('persons');
    await router.navigateByUrl('/persons?q=ana');
    await loads[0].arrive();

    await dialogDrawn(person);
  });

  it('opens nothing over a dialog opened meanwhile', async () => {
    void TestBed.inject(NewRecords).create('persons');
    TestBed.inject(HlmDialogService).open(OtherDialog);
    await dialogDrawn('#other');
    await loads[0].arrive();

    await settle();
    expect(drawn(person)).toBe(0);
  });

  it('opens over a dialog that was open when it was asked for, as the command palette is while it closes', async () => {
    TestBed.inject(HlmDialogService).open(OtherDialog);
    await dialogDrawn('#other');
    void TestBed.inject(NewRecords).create('persons');
    await loads[0].arrive();

    await dialogDrawn(person);
  });

  it('says to try again, or to reload, when the dialog cannot be loaded, and opens it the next time', async () => {
    const records = TestBed.inject(NewRecords);
    void records.create('persons');
    loads[0].fail();
    (await pendingRequest(http, '/')).flush('<html><head></head></html>');
    await vi.waitFor(() =>
      expect(shown).toHaveBeenCalledExactlyOnceWith('Could not open the dialog', 'Try again, or reload the page if it still does not open.'),
    );

    void records.create('persons');
    await loads[1].arrive();
    await dialogDrawn(person);
  });

  it('says to reload when the dialog cannot be loaded since a newer build is served', async () => {
    void TestBed.inject(NewRecords).create('persons');
    loads[0].fail();
    (await pendingRequest(http, '/')).flush('<html><head><script src="main-BBBB.js" type="module"></script></head></html>');

    await vi.waitFor(() =>
      expect(shown).toHaveBeenCalledExactlyOnceWith('Could not open the dialog', 'Kapwa has been updated. Reload to get the latest version.'),
    );
  });

  it('says nothing of a dialog that cannot be loaded once the user has gone to another page', async () => {
    void TestBed.inject(NewRecords).create('persons');
    await router.navigateByUrl('/places');
    loads[0].fail();

    await settle();
    http.expectNone('/');
    expect(shown).not.toHaveBeenCalled();
  });
});
