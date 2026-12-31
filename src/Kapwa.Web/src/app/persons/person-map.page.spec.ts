import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Router, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { expect, vi } from 'vitest';
import '../testing/layout';
import { routes } from '../app.routes';
import { DateView, PersonMapResult, PersonMapStop } from '../core/models';
import { Site, mapsOff } from '../core/site';
import { findButton, textOf } from '../testing/dialog';
import { pendingRequest } from '../testing/http';
import { address } from '../testing/list-page';
import { FakeMap, FakeMapEngine, provideFakeMapEngine } from '../testing/map';
import { missingRecordNotice } from '../testing/missing-record';

function year(normalized: string): DateView {
  return { normalized, sortDate: `${normalized}-01-01`, qualifier: 'exact', calendar: 'gregorian' };
}

const lyon = { placeId: 'lyon', mappedPlaceId: 'lyon', mappedPlaceDepth: 1, latitude: 45.764, longitude: 4.8357, untrusted: { placeName: 'Lyon', parentPath: 'France', mappedPlaceName: 'Lyon' } };
const paris = { placeId: 'paris', mappedPlaceId: 'paris', mappedPlaceDepth: 1, latitude: 48.8566, longitude: 2.3522, untrusted: { placeName: 'Paris', parentPath: 'France', mappedPlaceName: 'Paris' } };
/** A part of Lyon with no coordinates. */
const parish = { ...lyon, placeId: 'jean', isApproximate: true, untrusted: { placeName: 'Saint-Jean', parentPath: 'Lyon, France', mappedPlaceName: 'Lyon' } };

/** A fact of the person in Lyon, on the date given, unless more is said of it. */
function stop(factId: string, type: string, date: string | null, more: Partial<PersonMapStop> = {}): PersonMapStop {
  const own = date === null ? null : year(date);
  return {
    factId,
    type,
    date: own,
    recordDate: null,
    effectiveSortDate: (own ?? more.recordDate)?.sortDate ?? null,
    isApproximate: false,
    isOwnFact: true,
    isAlternative: false,
    ...lyon,
    ...more,
  };
}

function answerOf(stops: PersonMapStop[], more: Partial<PersonMapResult> = {}): PersonMapResult {
  return { id: 'p1', masked: false, stops, unmappedFactCount: 0, untrusted: { nameAsWritten: 'Al Reyes' }, ...more };
}

/** A life as the server lists it, by type: a birth in Lyon, a home in a part of it, a death in Paris. */
const life = [
  stop('birth', 'birth', '1880'),
  stop('burial', 'burial', null, paris),
  stop('death', 'death', '1950', paris),
  stop('home', 'residence', null, { ...parish, recordDate: year('1910') }),
];

interface PinSource {
  data: { features: { properties: Record<string, unknown>; geometry: { coordinates: number[] } }[] };
}

describe('PersonMapPage', () => {
  let http: HttpTestingController;
  let engine: FakeMapEngine;
  let harness: RouterTestingHarness;
  let root: HTMLElement;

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

  async function settle(): Promise<void> {
    await harness.fixture.whenStable();
    harness.detectChanges();
  }

  async function answer(body: PersonMapResult, personId = 'p1'): Promise<void> {
    (await pendingRequest(http, `/api/persons/${personId}/map`)).flush(body);
    await settle();
  }

  async function startedMap(): Promise<FakeMap> {
    await vi.waitFor(() => expect(engine.maps).toHaveLength(1));
    engine.maps[0].finishStyle();
    return engine.maps[0];
  }

  const pinsOf = (map: FakeMap, source = 'kapwa-pins') => (map.sources.get(source) as PinSource).data.features;
  const labels = (map: FakeMap) => pinsOf(map).map((pin) => pin.properties['label']);

  /** Has the pin with this label under the pointer, and fires the event there. */
  async function point(map: FakeMap, event: 'click' | 'mousemove', label: string | null, layerId = 'kapwa-pins'): Promise<void> {
    const pin = pinsOf(map).find((p) => p.properties['label'] === label);
    map.under = pin ? [{ layer: { id: layerId }, properties: pin.properties, geometry: { type: 'Point', ...pin.geometry } }] : [];
    map.fire(event, { point: { x: 1, y: 1 }, lngLat: { lng: 0, lat: 0 } });
    await settle();
  }

  const rowsIn = (section: string) => Array.from(root.querySelectorAll<HTMLButtonElement>(`${section} button[aria-pressed]`));
  const rowOf = (factId: string) => root.querySelector<HTMLButtonElement>(`[data-stop="${factId}"] button`)!;
  const pressed = () => Array.from(root.querySelectorAll('[aria-pressed="true"]'), (row) => row.closest('[data-stop]')!.getAttribute('data-stop'));
  const hovered = () => Array.from(root.querySelectorAll('[data-hovered]'), (row) => row.closest('[data-stop]')!.getAttribute('data-stop'));

  it('renders numbered stops rail, redirects merged person IDs, and handles disabled or masked states', async () => {
    await open('/persons/p1/map', false);
    await answer(answerOf(life));
    expect(root.querySelector('h1')!.textContent).toContain('Maps are disabled on this instance');
    expect(root.querySelector('a[href="/persons/p1"]')).not.toBeNull();
    expect(root.querySelector('app-map-canvas')).toBeNull();
    expect(engine.loads).toBe(0);

    TestBed.resetTestingModule();
    await open('/persons/p1/map');
    await answer(answerOf([], { masked: true, untrusted: { nameAsWritten: 'Living Reyes' } }));
    expect(root.querySelector('h1')!.textContent).toContain('No map of this person');
    expect(root.querySelector('app-map-canvas')).toBeNull();

    TestBed.resetTestingModule();
    await open('/persons/old/map?stop=death');
    await answer(answerOf(life), 'old');
    await answer(answerOf(life));
    expect(TestBed.inject(Router).url).toBe('/persons/p1/map?stop=death');
    expect(root.querySelector('h1')!.textContent).toContain('Al Reyes');

    expect(rowsIn('.dated').map(textOf)).toEqual([
      '1 Birth 1880 Lyon France',
      '2 Residence as of 1910 Approximate Saint-Jean Lyon, France Drawn at Lyon',
      '3 Death 1950 Paris France',
    ]);
    expect(root.querySelector('.undated h3')!.textContent).toContain('Undated');
    expect(rowsIn('.undated').map(textOf)).toEqual(['Burial Paris France']);

    // The map draws one pin for each point, with the numbers of all the stops there.
    const map = await startedMap();
    expect(labels(map)).toEqual(['1–2', '3']);
    expect(pressed()).toEqual(['death']);
    expect(pinsOf(map, 'kapwa-marked').map((pin) => pin.properties['label'])).toEqual(['3']);

    rowOf('birth').click();
    await settle();
    expect(pressed()).toEqual(['birth']);
    expect(address()).toEqual({ stop: 'birth' });
    expect(map.moves.at(-1)).toMatchObject({ center: [4.8357, 45.764], zoom: 8 });
    expect(pinsOf(map, 'kapwa-marked').map((pin) => pin.properties['label'])).toEqual(['1–2']);
  });

  it('follows the pointer over the pins and over the stops', async () => {
    await open('/persons/p1/map');
    await answer(answerOf(life));
    const map = await startedMap();
    const marked = () => pinsOf(map, 'kapwa-marked').map((pin) => pin.properties['label']);
    expect(marked()).toEqual([]);
    const drawn = map.sources.get('kapwa-pins');

    await point(map, 'mousemove', '1–2');
    expect(hovered()).toEqual(['birth', 'home']);
    await point(map, 'mousemove', null);
    expect(hovered()).toEqual([]);
    await point(map, 'mousemove', '3');
    expect(marked()).toEqual(['3']);
    map.fire('mouseout');
    await settle();
    expect(hovered()).toEqual([]);

    rowOf('death').dispatchEvent(new Event('mouseenter'));
    await settle();
    expect(marked()).toEqual(['3']);
    rowOf('death').dispatchEvent(new Event('mouseleave'));
    await settle();
    expect(marked()).toEqual([]);
    // Marking a pin leaves the pins themselves on the map as they are.
    expect(map.sources.get('kapwa-pins')).toBe(drawn);
  });

  it('draws the white edges under all the pins, and the edge of a hollow pin with the pin', async () => {
    await open('/persons/p1/map');
    await answer(answerOf(life));
    const map = await startedMap();
    const layer = (id: string) => map.layers.get(id) as { filter?: unknown; paint: Record<string, unknown> };

    expect([...map.layers.keys()]).toEqual(['kapwa-marked', 'kapwa-pin-edges', 'kapwa-pins', 'kapwa-numbers']);
    expect(layer('kapwa-pin-edges').filter).toEqual(['get', 'exact']);
    expect(layer('kapwa-pin-edges').paint).toEqual({ 'circle-color': '#ffffff', 'circle-radius': ['+', 2, layer('kapwa-pins').paint['circle-radius']] });
    expect(layer('kapwa-pins').paint).toMatchObject({ 'circle-stroke-color': '#6c329f', 'circle-stroke-width': ['case', ['get', 'exact'], 0, 2] });

    // The edge is part of its pin for the pointer too.
    await point(map, 'mousemove', '1–2', 'kapwa-pin-edges');
    expect(hovered()).toEqual(['birth', 'home']);
  });

  it('chooses the stop of the pin clicked, and asks which when there are several', async () => {
    await open('/persons/p1/map');
    await answer(answerOf(life.filter((s) => s.factId !== 'burial')));
    const map = await startedMap();
    const popup = () => engine.popups[engine.popups.length - 1].content as HTMLElement;

    await point(map, 'click', '3');
    expect(pressed()).toEqual(['death']);
    expect(Array.from(popup().childNodes, (line) => line.textContent)).toEqual(['3. Death', '1950', 'Paris, France']);

    await point(map, 'click', '1–2');
    expect(pressed()).toEqual([]);
    expect(popup().querySelector('p')!.textContent).toBe('2 stops here');
    const choices = Array.from(popup().querySelectorAll('button'));
    expect(choices.map((choice) => choice.textContent)).toEqual([
      '1. Birth1880 · Lyon, France',
      '2. Residenceas of 1910 · Saint-Jean, Lyon, France, drawn at Lyon',
    ]);
    choices[1].click();
    await settle();
    expect(pressed()).toEqual(['home']);
    // One of several chosen before stays chosen.
    await point(map, 'click', '1–2');
    expect(pressed()).toEqual(['home']);

    await point(map, 'click', null);
    expect(address()).toEqual({});
  });

  it('brings a stop chosen on the map into view in the list, with the links under it', async () => {
    await open('/persons/p1/map');
    await answer(answerOf(life.filter((s) => s.factId !== 'burial')));
    const map = await startedMap();
    const seen: Element[] = [];
    const scrolled = vi.spyOn(Element.prototype, 'scrollIntoView').mockImplementation(function (this: Element) {
      seen.push(this);
    });
    await point(map, 'click', '3');
    TestBed.tick();
    scrolled.mockRestore();
    expect(seen.slice(-2).map(textOf)).toEqual(['Go to the factGo to the place', '3 Death 1950 Paris France']);
  });

  it('puts later accounts under the first, and one alone when the first is not on the map', async () => {
    await open('/persons/p1/map?stop=birth2');
    await answer(
      answerOf(
        [
          stop('birth', 'birth', '1880'),
          stop('birth2', 'birth', '1870', { ...paris, isAlternative: true }),
          stop('child', 'birth', '1905', { isOwnFact: false }),
          stop('death2', 'death', '1951', { ...paris, isAlternative: true }),
        ],
        { unmappedFactCount: 1 },
      ),
    );
    expect(rowsIn('.dated').map(textOf)).toEqual([
      '1 Birth 1880 Lyon France',
      '2 Birth of a child 1905 Lyon France',
      '3 Death Alternative 1951 Paris France',
    ]);
    expect(textOf(root.querySelector('[data-stop="birth"] .alternatives')!)).toBe('Or 1870, Paris, France');
    expect(textOf(root)).toContain('3 stops on the map');
    expect(textOf(root)).toContain('1 fact not on the map');
    // The address of an account under another leads to that one.
    expect(pressed()).toEqual(['birth']);
    const map = await startedMap();
    expect(labels(map)).toEqual(['1–2', '3']);
  });

  it('says why there is nothing to draw, and when the person could not be loaded', async () => {
    await open('/persons/p1/map');
    await answer(answerOf([], { unmappedFactCount: 2 }));
    expect(root.querySelector('h1')!.textContent).toContain('Nothing to put on a map');
    expect(textOf(root)).toContain('2 facts of Al Reyes have a place, but none with coordinates.');
    expect(engine.loads).toBe(0);

    TestBed.resetTestingModule();
    await open('/persons/p1/map');
    await answer(answerOf([]));
    expect(textOf(root)).toContain('No fact of Al Reyes has a place.');

    TestBed.resetTestingModule();
    await open('/persons/p1/map');
    (await pendingRequest(http, '/api/persons/p1/map')).flush(null, { status: 500, statusText: 'Server Error' });
    await settle();
    findButton(root, 'Try again')!.click();
    (await pendingRequest(http, '/api/persons/p1/map')).flush(null, { status: 404, statusText: 'Not Found' });
    await settle();
    expect(missingRecordNotice(root).heading).toBe('No such person');
  });
});
