import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { PlacePage } from './place.page';
import { PlacePageView } from '../core/models';
import { dialogDrawn, findButton, noContent, typeInto } from '../testing/dialog';
import { pendingRequest } from '../testing/http';

const url = '/api/places/pl2';

function place(overrides: Partial<PlacePageView> = {}): PlacePageView {
  return {
    id: 'pl2',
    version: 1,
    untrusted: { name: 'Maribojoc' },
    ancestors: [{ id: 'pl1', parentPlaceId: null, untrusted: { name: 'Bohol' } }],
    children: [{ id: 'pl3', parentPlaceId: 'pl2', untrusted: { name: 'Jandig' } }],
    factCount: 2,
    ...overrides,
  };
}

describe('PlacePage', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([{ path: 'places/:placeId', component: PlacePage }])],
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    document.body.querySelectorAll('.cdk-overlay-container').forEach((c) => (c.innerHTML = ''));
  });

  async function open(body: PlacePageView | null): Promise<HTMLElement> {
    const harness = await RouterTestingHarness.create('/places/pl2');
    const request = await pendingRequest(http, url);
    if (body) {
      request.flush(body);
    } else {
      request.flush({ code: 'place_not_found', message: 'no' }, { status: 404, statusText: 'Not Found' });
    }
    await harness.fixture.whenStable();
    harness.detectChanges();
    return harness.routeNativeElement as HTMLElement;
  }

  it('shows a place with the places above and below it', async () => {
    const el = await open(place());
    expect(el.querySelector('h1')!.textContent).toContain('Maribojoc');
    const above = Array.from(el.querySelectorAll('.ancestors a'));
    expect(above.map((a) => a.textContent!.trim())).toEqual(['Bohol']);
    expect(above[0].getAttribute('href')).toBe('/places/pl1');
    const below = Array.from(el.querySelectorAll('.children a'));
    expect(below.map((a) => a.textContent!.trim())).toEqual(['Jandig']);
    expect(below[0].getAttribute('href')).toBe('/places/pl3');
    expect(el.textContent).toContain('2 facts');
  });

  it('shows the ancestors from the parent up to the root', async () => {
    const el = await open(
      place({
        ancestors: [
          { id: 'pl1', parentPlaceId: 'pl0', untrusted: { name: 'Bohol' } },
          { id: 'pl0', parentPlaceId: null, untrusted: { name: 'Philippines' } },
        ],
      }),
    );
    expect(Array.from(el.querySelectorAll('.ancestors a')).map((a) => a.textContent!.trim())).toEqual(['Bohol', 'Philippines']);
  });

  it('renames a place and moves it under another', async () => {
    const el = await open(place());
    findButton(el, 'Edit')!.click();
    await dialogDrawn('app-place-dialog');
    expect(document.body.querySelector<HTMLInputElement>('#place-name')!.value).toBe('Maribojoc');
    typeInto('#place-name', 'Loon');
    typeInto('#place-picker-search', 'cebu');
    findButton(document.body.querySelector('app-place-dialog')!, 'Search')!.click();
    (await pendingRequest(http, '/api/search?q=cebu&kind=place')).flush({
      kind: 'place',
      truncated: false,
      results: [{ id: 'pl9', sex: null, livingStatus: null, parentPlaceId: null, untrusted: { nameAsWritten: 'Cebu', writtenAs: null, writtenInSourceTitle: null } }],
    });
    TestBed.tick();
    document.body.querySelector<HTMLButtonElement>('app-place-dialog button.hit')!.click();
    document.body.querySelector<HTMLButtonElement>('app-place-dialog button[type="submit"]')!.click();
    const put = http.expectOne(url);
    expect(put.request.method).toBe('PUT');
    expect(put.request.body).toEqual({ name: 'Loon', parentPlaceId: 'pl9' });
    put.flush(null, noContent);
    (await pendingRequest(http, url)).flush(place({ untrusted: { name: 'Loon' } }));
    await vi.waitFor(() => {
      TestBed.tick();
      expect(el.querySelector('h1')!.textContent).toContain('Loon');
    });
  });

  it('starts the dialog on the place\'s parent and sends none when it is cleared', async () => {
    const el = await open(place());
    findButton(el, 'Edit')!.click();
    await dialogDrawn('app-place-dialog');
    expect(document.body.querySelector('app-place-dialog')!.textContent).toContain('Bohol');
    findButton(document.body.querySelector('app-place-dialog')!, 'Clear')!.click();
    document.body.querySelector<HTMLButtonElement>('app-place-dialog button[type="submit"]')!.click();
    const put = http.expectOne(url);
    expect(put.request.body).toEqual({ name: 'Maribojoc', parentPlaceId: null });
    put.flush(null, noContent);
    (await pendingRequest(http, url)).flush(place({ ancestors: [] }));
  });

  it("shows the server's message when a place would sit under itself", async () => {
    const el = await open(place());
    findButton(el, 'Edit')!.click();
    await dialogDrawn('app-place-dialog');
    document.body.querySelector<HTMLButtonElement>('app-place-dialog button[type="submit"]')!.click();
    http
      .expectOne(url)
      .flush({ code: 'invalid_parent', message: 'A place cannot sit under itself.' }, { status: 400, statusText: 'Bad Request' });
    await new Promise((resolve) => setTimeout(resolve));
    TestBed.tick();
    const dialog = document.body.querySelector('app-place-dialog')!;
    expect(dialog.textContent).toContain('A place cannot sit under itself.');
    expect(dialog.querySelector<HTMLButtonElement>('button[type="submit"]')!.disabled).toBe(false);
  });

  it('shows a message for an unknown place', async () => {
    const el = await open(null);
    expect(el.textContent).toContain('No such place.');
    expect(findButton(el, 'Edit')).toBeUndefined();
  });
});
