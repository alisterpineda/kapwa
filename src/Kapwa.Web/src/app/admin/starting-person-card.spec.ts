import '../testing/layout';
import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Router, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { expect, vi } from 'vitest';
import { routes } from '../app.routes';
import { RelatedPersonView } from '../core/models';
import { confirmDialog, dialogDrawn, findButton, hostConfirmations, noContent, textOf } from '../testing/dialog';
import { openRequest, pendingRequest } from '../testing/http';
import { noMaps } from '../testing/map';
import { personHit, pickPerson } from '../testing/person-picker';

const henry: RelatedPersonView = {
  personId: 'p1',
  sex: 'male',
  untrusted: { nameAsWritten: 'Henry Venthorpe' },
  life: { birth: { sortDate: '1871-01-01', year: 1871 } as never, death: null },
};

describe('StartingPersonCard', () => {
  let http: HttpTestingController;
  let harness: RouterTestingHarness;

  beforeEach(async () => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter(routes)],
    });
    http = TestBed.inject(HttpTestingController);
    harness = await RouterTestingHarness.create();
  });

  const card = () => (harness.routeNativeElement as HTMLElement).querySelector<HTMLElement>('app-starting-person-card')!;
  const chosenLink = () => card().querySelector<HTMLAnchorElement>('a[href^="/persons/"]');
  const save = () => findButton(card(), 'Save')!;

  async function draw(): Promise<void> {
    await harness.fixture.whenStable();
    harness.detectChanges();
  }

  /** Opens Admin › System on a tree that starts from `person`. */
  async function open(person: RelatedPersonView | null): Promise<void> {
    const navigation = harness.navigateByUrl('/admin/system');
    (await pendingRequest(http, '/api/auth/me')).flush({ userId: 'u1', userName: 'owner', role: 'admin' });
    (await pendingRequest(http, '/api/admin/system')).flush({ siteName: null, defaultSiteName: 'Kapwa', siteNameMax: 60, maps: noMaps });
    (await pendingRequest(http, '/api/admin/home')).flush({ startingPerson: person });
    await navigation;
    await draw();
  }

  async function press(text: string): Promise<void> {
    findButton(card(), text)!.click();
    await draw();
  }

  async function pick(id: string, name: string): Promise<void> {
    await pickPerson(http, card(), name, personHit(id, name));
    await draw();
  }

  /** What Save sends, answered with the message of a refusal when one is given. */
  async function sent(refused?: string): Promise<unknown> {
    save().click();
    const put = await openRequest(http, (r) => r.method === 'PUT' && r.url === '/api/admin/home');
    if (refused) {
      put.flush({ code: 'record_not_found', message: refused }, { status: 404, statusText: 'Not Found' });
    } else {
      put.flush(null, noContent);
    }
    await draw();
    return put.request.body;
  }

  it('chooses, changes and clears the starting person', async () => {
    await open(null);
    expect(textOf(card().querySelector('h2')!)).toBe('Starting person');
    expect(save().disabled).toBe(true);
    await pick('p1', 'Henry Venthorpe');
    expect(chosenLink()!.getAttribute('href')).toBe('/persons/p1');
    expect(textOf(card())).toContain('Unsaved changes');
    http.expectNone('/api/admin/home');
    expect(await sent()).toEqual({ personId: 'p1' });
    expect(textOf(card())).toContain('Saved');
    expect(save().disabled).toBe(true);

    await press('Choose someone else');
    await pick('p2', 'Edith Pell');
    expect(await sent('The person does not exist.')).toEqual({ personId: 'p2' });
    expect(textOf(card().querySelector('[hlmAlert]')!)).toBe('The person does not exist.');
    expect(textOf(chosenLink()!)).toBe('Edith Pell');
    await press('Discard');
    expect(textOf(chosenLink()!)).toBe('Henry Venthorpe');
    expect(card().querySelector('[hlmAlert]')).toBeNull();

    await press('Clear');
    expect(chosenLink()).toBeNull();
    expect(await sent()).toEqual({ personId: null });
    expect(save().disabled).toBe(true);
  });

  it('names the person the tree starts from, and goes back to them from an open search', async () => {
    await open(henry);
    expect(textOf(chosenLink()!)).toBe('Henry Venthorpe');
    expect(textOf(card())).toContain('b. 1871');
    await press('Choose someone else');
    expect(chosenLink()).toBeNull();
    expect(save().disabled).toBe(true);
    await press('Discard');
    expect(textOf(chosenLink()!)).toBe('Henry Venthorpe');
  });

  it('asks before the page is left with a choice that is not saved', async () => {
    await open(henry);
    hostConfirmations();
    const unload = () => {
      const event = new Event('beforeunload', { cancelable: true });
      window.dispatchEvent(event);
      return event.defaultPrevented;
    };
    expect(unload()).toBe(false);
    await press('Choose someone else');
    await pick('p2', 'Edith Pell');
    expect(unload()).toBe(true);

    const router = TestBed.inject(Router);
    const leaving = router.navigateByUrl('/admin/access');
    await dialogDrawn(confirmDialog);
    findButton(document.body.querySelector(confirmDialog)!, 'Cancel')!.click();
    TestBed.tick();
    await vi.waitFor(() => expect(document.body.querySelector(confirmDialog)).toBeNull());
    expect(await leaving).toBe(false);
    expect(router.url).toBe('/admin/system');
  });

  it('loads the starting person again when Try again is pressed after a failure', async () => {
    const navigation = harness.navigateByUrl('/admin/system');
    (await pendingRequest(http, '/api/auth/me')).flush({ userId: 'u1', userName: 'owner', role: 'admin' });
    (await pendingRequest(http, '/api/admin/system')).flush({ siteName: null, defaultSiteName: 'Kapwa', siteNameMax: 60, maps: noMaps });
    (await pendingRequest(http, '/api/admin/home')).flush(null, { status: 500, statusText: 'Server Error' });
    await navigation;
    await draw();
    expect(textOf(card().querySelector('[role="alert"]')!)).toContain('Could not load the starting person.');
    findButton(card(), 'Try again')!.click();
    (await pendingRequest(http, '/api/admin/home')).flush({ startingPerson: henry });
    await draw();
    expect(textOf(chosenLink()!)).toBe('Henry Venthorpe');
  });
});
