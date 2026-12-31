import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { expect, vi } from 'vitest';
import { routes } from '../app.routes';
import { PlaceMapPin, PlaceMapResult } from '../core/models';
import { Site, mapsOff } from '../core/site';
import { clearOverlays, findButton, textOf } from '../testing/dialog';
import { openRequest, pendingRequest } from '../testing/http';
import { address, paramsOf } from '../testing/list-page';
import { FakeMap, FakeMapEngine, provideFakeMapEngine } from '../testing/map';
import { PlacesMapPage } from './places-map.page';

function pin(placeId: string, name: string, more: Partial<PlaceMapPin> = {}): PlaceMapPin {
  return {
    placeId,
    latitude: 45.764,
    longitude: 4.8357,
    depth: 1,
    directFactCount: 2,
    rolledUpFactCount: 0,
    rolledUpPlaceCount: 0,
    rolledUpPlaces: [],
    untrusted: { name, parentPath: 'France' },
    ...more,
  };
}

const lyon = pin('lyon', 'Lyon', {
  directFactCount: 1,
  rolledUpFactCount: 3,
  rolledUpPlaceCount: 2,
  rolledUpPlaces: [
    { id: 'jean', factCount: 2, untrusted: { name: 'Saint-Jean' } },
    { id: 'paul', factCount: 1, untrusted: { name: 'Saint-Paul' } },
  ],
});
const paris = pin('paris', 'Paris', {
  latitude: 48.8566,
  longitude: 2.3522,
  directFactCount: 0,
  rolledUpFactCount: 1,
  rolledUpPlaceCount: 1,
  rolledUpPlaces: [{ id: 'marais', factCount: 1, untrusted: { name: 'Le Marais' } }],
});

function answerOf(pins: PlaceMapPin[], more: Partial<PlaceMapResult> = {}): PlaceMapResult {
  return { pins, unmappedPlaceCount: 0, availableFactTypes: ['birth', 'death'], ...more };
}

/** What the page draws from a source of pins. */
interface PinSource {
  cluster?: boolean;
  clusterProperties?: unknown;
  data: { features: { properties: Record<string, unknown> }[] };
}

describe('PlacesMapPage', () => {
  let http: HttpTestingController;
  let engine: FakeMapEngine;
  let harness: RouterTestingHarness;
  let root: HTMLElement;

  afterEach(() => clearOverlays());

  async function open(url: string, enabled = true): Promise<void> {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), provideFakeMapEngine(), provideRouter(routes)],
    });
    http = TestBed.inject(HttpTestingController);
    engine = TestBed.inject(FakeMapEngine);
    TestBed.inject(Site).maps.set(enabled ? { enabled, lightStyleUrl: '/light.json', darkStyleUrl: '/dark.json' } : mapsOff);
    harness = await RouterTestingHarness.create();
    const navigation = harness.navigateByUrl(url);
    (await pendingRequest(http, '/api/auth/me')).flush({ userId: 'u1', userName: 'viewer', role: 'viewer' });
    await navigation;
    root = harness.routeNativeElement as HTMLElement;
    harness.detectChanges();
  }

  /** Answers the page's read of the map, null for a failure, and gives the parameters it was sent with. */
  async function answer(body: PlaceMapResult | null): Promise<Record<string, string | string[]>> {
    const request = await openRequest(http, (r) => r.url === '/api/places/map');
    request.flush(body, body ? {} : { status: 500, statusText: 'Server Error' });
    await settle();
    return paramsOf(request);
  }

  async function settle(): Promise<void> {
    await harness.fixture.whenStable();
    harness.detectChanges();
  }

  async function startedMap(): Promise<FakeMap> {
    await vi.waitFor(() => expect(engine.maps).toHaveLength(1));
    engine.maps[0].finishStyle();
    return engine.maps[0];
  }

  /** Clicks the pin of the place, as MapLibre would find it under the pointer. */
  async function clickPin(map: FakeMap, placeId: string): Promise<void> {
    map.under = [{ layer: { id: 'kapwa-pins' }, properties: { placeId }, geometry: { type: 'Point', coordinates: [4.83, 45.76] } }];
    map.fire('click', { point: { x: 1, y: 1 }, lngLat: { lng: 4.83, lat: 45.76 } });
    await settle();
  }

  const listed = () => Array.from(root.querySelectorAll('.plotted button'), (button) => textOf(button));
  const inList = (name: string) => Array.from(root.querySelectorAll<HTMLButtonElement>('.plotted button')).find((b) => textOf(b).startsWith(name))!;
  const chosen = () => root.querySelector('.chosen');

  function setYear(end: 'From' | 'To', year: string): void {
    const box = root.querySelector<HTMLInputElement>(`input[aria-label="${end} year"]`)!;
    box.value = year;
    box.dispatchEvent(new Event('change'));
    harness.detectChanges();
  }

  it('renders disabled notice when maps are off, syncs filters to URL, and lists plotted and unmapped places accessibly', async () => {
    await open('/places/map', false);
    expect(harness.routeDebugElement!.componentInstance).toBeInstanceOf(PlacesMapPage);
    expect(root.querySelector('h1')!.textContent).toContain('Maps are disabled on this instance');
    expect(root.querySelector('a[href="/places"]')).not.toBeNull();
    expect(engine.loads).toBe(0);
    http.verify();

    TestBed.resetTestingModule();
    await open('/places/map');
    expect(await answer(answerOf([lyon, paris], { unmappedPlaceCount: 4 }))).toEqual({});
    expect(root.querySelector('h1')!.textContent).toContain('Places map');
    expect(listed()).toEqual([
      'Lyon France 1 fact here · 3 in 2 unmapped places within',
      'Paris France 1 fact in 1 unmapped place within',
    ]);
    const unmapped = root.querySelector<HTMLAnchorElement>('a[href="/places?coordinates=none"]')!;
    expect(textOf(unmapped)).toBe('4 places not on the map');

    setYear('From', '1890');
    expect(await answer(answerOf([lyon]))).toEqual({ yearFrom: '1890' });
    setYear('To', '1900');
    expect(await answer(answerOf([lyon]))).toEqual({ yearFrom: '1890', yearTo: '1900' });
    root.querySelector<HTMLElement>('[role="switch"]')!.click();
    expect(await answer(answerOf([lyon]))).toEqual({ yearFrom: '1890', yearTo: '1900', includeRolledUp: 'false' });
    root.querySelector<HTMLElement>('button[aria-label="Filter by fact type"]')!.click();
    harness.detectChanges();
    document.body.querySelector<HTMLElement>('[role="checkbox"]')!.click();
    expect(await answer(answerOf([]))).toEqual({ type: 'birth', yearFrom: '1890', yearTo: '1900', includeRolledUp: 'false' });
    expect(address()).toEqual({ type: 'birth', yearFrom: '1890', yearTo: '1900', includeRolledUp: 'false' });
    expect(root.textContent).toContain('No places match');

    findButton(root, 'Reset')!.click();
    expect(await answer(answerOf([lyon]))).toEqual({});
    expect(address()).toEqual({});
    expect(listed()).toHaveLength(1);

    // Two places at the same coordinates have their pins one over the other.
    const map = await startedMap();
    const old = pin('old', 'Lugdunum', { directFactCount: 5 });
    setYear('To', '1950');
    await answer(answerOf([lyon, old, paris]));
    await clickPin(map, 'old');
    const content = engine.popups[engine.popups.length - 1].content as HTMLElement;
    expect(content.querySelector('p')!.textContent).toBe('2 places here');
    const choices = Array.from(content.querySelectorAll('button'));
    expect(choices.map((choice) => choice.textContent)).toEqual([
      'Lyon1 fact here · 3 in 2 unmapped places within',
      'Lugdunum5 facts here',
    ]);
    expect(chosen()).toBeNull();
    choices[0].click();
    await settle();
    expect(textOf(chosen()!)).toContain('Lyon');
    // The pin drawn on top is not taken for the place chosen.
    await clickPin(map, 'old');
    expect(textOf(chosen()!)).toContain('Lyon');
    expect(address()).toEqual({ yearTo: '1950', place: 'lyon' });
  });

  it('reads the filters from the address, leaving out what it does not know', async () => {
    await open('/places/map?type=birth,party&yearFrom=1890&yearTo=1800&includeRolledUp=no');
    expect(await answer(answerOf([lyon]))).toEqual({ type: 'birth' });
    expect(root.querySelector('button[aria-label="Fact type: Birth"]')).not.toBeNull();
  });

  it('says what is wrong with the years typed, and asks for none of them', async () => {
    await open('/places/map?yearTo=1900');
    await answer(answerOf([lyon]));
    setYear('From', '1950');
    expect(root.querySelector('[role="alert"]')!.textContent).toContain('The first year is after the last.');
    setYear('From', 'long ago');
    expect(root.querySelector('[role="alert"]')!.textContent).toContain('Write each year as a number from 1 to 9999.');
    // They stay to be corrected when something else in the address changes.
    inList('Lyon').click();
    await settle();
    expect(root.querySelector<HTMLInputElement>('input[aria-label="From year"]')!.value).toBe('long ago');
    expect(root.querySelector('[role="alert"]')).not.toBeNull();
    http.expectNone((r) => r.url === '/api/places/map');
    expect(address()).toEqual({ yearTo: '1900', place: 'lyon' });

    setYear('From', '');
    expect(root.querySelector('[role="alert"]')).toBeNull();
  });

  it('empties the years on Reset, also those that could not be read', async () => {
    await open('/places/map?type=birth');
    await answer(answerOf([lyon]));
    setYear('From', 'long ago');
    expect(root.querySelector('[role="alert"]')).not.toBeNull();
    findButton(root, 'Reset')!.click();
    await answer(answerOf([lyon]));
    expect(root.querySelector<HTMLInputElement>('input[aria-label="From year"]')!.value).toBe('');
    expect(root.querySelector('[role="alert"]')).toBeNull();
    expect(address()).toEqual({});
  });

  it('draws pins in clusters that add up facts and places, telling places with facts of their own from the others', async () => {
    await open('/places/map');
    await answer(answerOf([lyon, paris]));
    const map = await startedMap();
    const source = map.sources.get('kapwa-places') as PinSource;
    expect(source.cluster).toBe(true);
    expect(source.clusterProperties).toEqual({ factTotal: ['+', ['get', 'totalFacts']], placeTotal: ['+', ['get', 'totalPlaces']] });
    expect(source.data.features.map((feature) => feature.properties)).toEqual([
      { placeId: 'lyon', exact: true, totalFacts: 4, totalPlaces: 3 },
      { placeId: 'paris', exact: false, totalFacts: 1, totalPlaces: 1 },
    ]);
  });

  it('chooses the place in the address and looks at it, and says when it has no pin', async () => {
    await open('/places/map?place=paris');
    await answer(answerOf([lyon, paris]));
    expect(textOf(chosen()!)).toContain('Paris');
    expect(chosen()!.querySelector('a[href="/places/paris"]')).not.toBeNull();
    expect(chosen()!.querySelector('a[href="/places/marais"]')!.textContent).toBe('Le Marais');
    await startedMap();
    const looks = [engine.maps[0].options, ...engine.maps[0].moves];
    expect(looks[looks.length - 1]).toMatchObject({ center: [2.3522, 48.8566], zoom: 8 });

    setYear('To', '1700');
    await answer(answerOf([lyon]));
    expect(chosen()!.querySelector('a[href="/places/paris"]')).not.toBeNull();
    expect(textOf(chosen()!)).toContain('has no pin');
  });

  it('keeps the list and the map on the same place', async () => {
    await open('/places/map');
    await answer(answerOf([lyon, paris]));
    const map = await startedMap();
    const pins = map.sources.get('kapwa-places');
    expect(map.moves.at(-1) ?? map.options.bounds).toEqual([[2.3522, 45.764], [4.8357, 48.8566]]);

    inList('Paris').click();
    await settle();
    expect(inList('Paris').getAttribute('aria-pressed')).toBe('true');
    expect(map.moves.at(-1)).toMatchObject({ center: [2.3522, 48.8566] });
    const halo = () => (map.sources.get('kapwa-chosen') as PinSource).data.features.map((f) => f.properties['placeId']);
    expect(halo()).toEqual(['paris']);

    await clickPin(map, 'lyon');
    expect(inList('Lyon').getAttribute('aria-pressed')).toBe('true');
    expect(inList('Paris').getAttribute('aria-pressed')).toBe('false');
    expect(address()).toEqual({ place: 'lyon' });
    expect(halo()).toEqual(['lyon']);
    // Marking the pin leaves the popup open and the pins as they are.
    const popup = engine.popups[engine.popups.length - 1];
    expect(popup.open).toBe(true);
    expect(Array.from(popup.content!.childNodes, (line) => line.textContent)).toEqual(['Lyon', '1 fact here · 3 in 2 unmapped places within']);
    expect(map.sources.get('kapwa-places')).toBe(pins);
    http.expectNone((r) => r.url === '/api/places/map');

    // The mark around the chosen pin lies over a cluster the pin is in, and lets the click through to it.
    const at = { type: 'Point', coordinates: [4.83, 45.76] };
    map.under = [
      { layer: { id: 'kapwa-chosen' }, properties: { placeId: 'lyon' }, geometry: at },
      { layer: { id: 'kapwa-clusters' }, properties: { cluster: true, cluster_id: 1 }, geometry: at },
    ];
    map.fire('click', { point: { x: 1, y: 1 }, lngLat: { lng: 4.83, lat: 45.76 } });
    await vi.waitFor(() => expect(map.moves.at(-1)).toEqual({ center: [4.83, 45.76], zoom: 9 }));

    map.under = [];
    map.fire('click', { point: { x: 1, y: 1 }, lngLat: { lng: 0, lat: 0 } });
    await settle();
    expect(chosen()).toBeNull();
    expect(address()).toEqual({});
  });

  it('says when no place has coordinates, and when the places could not be loaded', async () => {
    await open('/places/map');
    await answer(null);
    expect(root.textContent).toContain('Could not load the places.');
    findButton(root, 'Try again')!.click();
    harness.detectChanges();
    await answer(answerOf([]));
    expect(root.textContent).toContain('No place with a fact has coordinates yet.');
  });
});
