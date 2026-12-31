import '../testing/layout';
import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { vi } from 'vitest';
import { PlacePage } from '../places/place.page';
import { noContent } from '../testing/dialog';
import { pendingRequest } from '../testing/http';
import { answerPins, namedRecord } from '../testing/kept-records';
import { signInAs } from '../testing/session';
import { Toasts } from './toasts';

const place = {
  id: 'pl2',
  version: 1,
  untrusted: { name: 'Ashmere', alternativeNames: [], notes: null },
  ancestors: [],
  children: [],
  factCount: 0,
  personCount: 0,
  citationCount: 0,
  withPlacesWithin: { factCount: 0, personCount: 0, citationCount: 0 },
};

describe('PinButton', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([{ path: 'places/:placeId', component: PlacePage }])],
    });
    http = TestBed.inject(HttpTestingController);
  });

  async function open(): Promise<{ harness: RouterTestingHarness; el: HTMLElement }> {
    const harness = await RouterTestingHarness.create('/places/pl2');
    (await pendingRequest(http, '/api/places/pl2')).flush(place);
    await settle(harness);
    return { harness, el: harness.routeNativeElement as HTMLElement };
  }

  async function settle(harness: RouterTestingHarness): Promise<void> {
    await harness.fixture.whenStable();
    harness.detectChanges();
  }

  const buttonIn = (el: HTMLElement) => el.querySelector<HTMLButtonElement>('header app-pin-button button')!;
  const stateOf = (button: HTMLButtonElement) => [button.getAttribute('aria-label'), button.getAttribute('aria-pressed')];
  const url = '/api/preferences/pins/place/pl2';

  it('pins and unpins the record of the page for every reader with a session', async () => {
    signInAs('guest');
    const failed = vi.spyOn(TestBed.inject(Toasts), 'error').mockImplementation(() => undefined);
    const { harness, el } = await open();
    await answerPins(http, [namedRecord('place', 'pl1', 'Calderwick')]);
    await settle(harness);
    const button = buttonIn(el);
    expect(stateOf(button)).toEqual(['Pin Ashmere', 'false']);

    button.click();
    harness.detectChanges();
    expect(stateOf(button)).toEqual(['Unpin Ashmere', 'true']);
    http.expectOne({ method: 'PUT', url }).flush(null, noContent);
    await settle(harness);
    expect(stateOf(button)).toEqual(['Unpin Ashmere', 'true']);

    button.click();
    harness.detectChanges();
    expect(stateOf(button)).toEqual(['Pin Ashmere', 'false']);
    http.expectOne({ method: 'DELETE', url }).flush(null, noContent);
    await settle(harness);
    expect(failed).not.toHaveBeenCalled();

    button.click();
    harness.detectChanges();
    const message = 'You have 50 pins, the most there can be. Unpin a record to pin another.';
    http.expectOne({ method: 'PUT', url }).flush({ code: 'too_many_pins', message }, { status: 400, statusText: 'Bad Request' });
    await settle(harness);
    expect(stateOf(button)).toEqual(['Pin Ashmere', 'false']);
    expect(failed).toHaveBeenCalledExactlyOnceWith('Could not pin the record', message);
  });

  it('shows a record pinned before as pinned', async () => {
    signInAs('viewer');
    const { harness, el } = await open();
    await answerPins(http, [namedRecord('place', 'pl2', 'Ashmere')]);
    await settle(harness);
    expect(stateOf(buttonIn(el))).toEqual(['Unpin Ashmere', 'true']);
  });

  it('shows the pin of a merged record once its address leads to the one kept', async () => {
    signInAs('viewer');
    const { harness, el } = await open();
    await answerPins(http, [namedRecord('place', 'pl1', 'Ashmere village')]);
    await settle(harness);
    expect(stateOf(buttonIn(el))).toEqual(['Pin Ashmere', 'false']);

    void harness.navigateByUrl('/places/pl1');
    (await pendingRequest(http, '/api/places/pl1')).flush(place);
    await answerPins(http, [namedRecord('place', 'pl2', 'Ashmere')]);
    (await pendingRequest(http, '/api/places/pl2')).flush(place);
    await settle(harness);
    expect(stateOf(buttonIn(harness.routeNativeElement as HTMLElement))).toEqual(['Unpin Ashmere', 'true']);
  });

  it('is not there with no session, and asks nothing', async () => {
    const { el } = await open();
    expect(el.querySelector('h1')!.textContent).toContain('Ashmere');
    expect(buttonIn(el)).toBeNull();
    http.expectNone((r) => r.url.startsWith('/api/preferences'));
  });
});
