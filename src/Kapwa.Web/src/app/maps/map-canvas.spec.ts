import { Component, signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { expect, vi } from 'vitest';
import { Site } from '../core/site';
import { AppTheme } from '../core/theme';
import { findButton, textOf } from '../testing/dialog';
import { FakeMap, FakeMapEngine, provideFakeMapEngine } from '../testing/map';
import { MapCamera, MapCanvas, MapFeature, MapLayer, MapPoint, MapPopupContent, MapSources } from './map-canvas';

const lyon: MapPoint = { latitude: 45.764, longitude: 4.8357 };
const paris: MapPoint = { latitude: 48.8566, longitude: 2.3522 };

function places(...names: string[]): MapSources {
  return {
    'kapwa-places': {
      type: 'geojson',
      data: {
        type: 'FeatureCollection',
        features: names.map((name) => ({
          type: 'Feature',
          properties: { name },
          geometry: { type: 'Point', coordinates: [lyon.longitude, lyon.latitude] },
        })),
      },
    },
  };
}

@Component({
  imports: [MapCanvas],
  template: `
    <app-map-canvas
      [label]="label()"
      [camera]="camera()"
      [sources]="sources()"
      [layers]="layers()"
      [popup]="popup"
      (clicked)="clicked.push($event)"
      (featureClicked)="features.push($event)"
      (featureHovered)="hovered.push($event)"
    />
  `,
})
class Host {
  readonly label = signal('Places');
  readonly camera = signal<MapCamera>({ center: lyon, zoom: 8 });
  readonly sources = signal(places('Lyon'));
  readonly layers = signal<readonly MapLayer[]>([{ id: 'kapwa-pins', type: 'circle', source: 'kapwa-places' }]);
  choices: MapPopupContent['choices'];
  readonly popup = (feature: MapFeature): MapPopupContent | null => ({
    title: String(feature.properties['name']),
    lines: ['2 facts here'],
    choices: this.choices,
  });
  readonly clicked: MapPoint[] = [];
  readonly features: MapFeature[] = [];
  readonly hovered: (MapFeature | null)[] = [];
}

describe('MapCanvas', () => {
  let engine: FakeMapEngine;
  let fixture: ComponentFixture<Host>;
  let root: HTMLElement;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideFakeMapEngine()] });
    engine = TestBed.inject(FakeMapEngine);
    TestBed.inject(Site).maps.set({ enabled: true, lightStyleUrl: '/styles/light.json', darkStyleUrl: '/styles/dark.json' });
    TestBed.inject(AppTheme).choose('light');
  });

  // The theme chosen outlasts a spec, and other files' specs may run in the same window.
  afterEach(() => {
    localStorage.clear();
    document.documentElement.classList.remove('dark');
  });

  function draw(): void {
    fixture = TestBed.createComponent(Host);
    root = fixture.nativeElement as HTMLElement;
    TestBed.tick();
  }

  /** Draws the component and waits for its map to start. */
  async function start(): Promise<FakeMap> {
    draw();
    await vi.waitFor(() => expect(engine.maps).toHaveLength(1));
    return engine.maps[0];
  }

  function alertText(): string | null {
    TestBed.tick();
    const alert = root.querySelector('[hlmAlert]');
    return alert && textOf(alert);
  }

  it('reattaches layers on theme change, renders popup text safely without HTML injection, and falls back when WebGL or tiles fail', async () => {
    const map = await start();
    expect(map.styles).toEqual(['/styles/light.json']);
    // Nothing can be put on a map before its style has loaded.
    expect(map.sources.size).toBe(0);
    map.finishStyle();
    expect([...map.sources.keys()]).toEqual(['kapwa-places']);
    expect([...map.layers.keys()]).toEqual(['kapwa-pins']);

    TestBed.inject(AppTheme).choose('dark');
    TestBed.tick();
    expect(map.styles).toEqual(['/styles/light.json', '/styles/dark.json']);
    expect(map.sources.size).toBe(0);
    map.finishStyle();
    expect([...map.sources.keys()]).toEqual(['kapwa-places']);
    expect([...map.layers.keys()]).toEqual(['kapwa-pins']);
    expect(engine.maps).toHaveLength(1);

    const name = '<img src=x onerror=alert(1)>';
    map.under = [{ layer: { id: 'kapwa-pins' }, properties: { name }, geometry: { type: 'Point', coordinates: [4.8357, 45.764] } }];
    map.fire('click', { point: { x: 1, y: 1 }, lngLat: { lng: 0, lat: 0 } });
    const [popup] = engine.popups;
    const content = popup.content as HTMLElement;
    expect(popup.open).toBe(true);
    expect(popup.at).toEqual([4.8357, 45.764]);
    expect(content.querySelector('img')).toBeNull();
    expect([...content.children].map((line) => line.textContent)).toEqual([name, '2 facts here']);

    expect(alertText()).toBeNull();
    map.fire('error', { error: new Error('Failed to fetch'), sourceId: 'openmaptiles' });
    expect(alertText()).toContain('Some of the map could not be loaded.');
    fixture.destroy();
    expect(map.removed).toBe(true);

    engine.webGl = false;
    draw();
    expect(alertText()).toContain("This browser can't draw maps");
    expect(engine.maps).toHaveLength(1);
    expect(engine.loads).toBe(1);
  });

  it('says when the style cannot be loaded, and asks for it again on Try again', async () => {
    const map = await start();
    map.fire('error', { error: new Error('Not Found') });
    expect(alertText()).toContain('Could not load the map.');

    findButton(root, 'Try again')!.click();
    expect(alertText()).toBeNull();
    expect(map.styles).toEqual(['/styles/light.json', '/styles/light.json']);
    map.finishStyle();
    expect([...map.sources.keys()]).toEqual(['kapwa-places']);
    expect(alertText()).toBeNull();
  });

  it('starts the map on Try again after the map code could not be loaded', async () => {
    engine.offline = true;
    draw();
    await vi.waitFor(() => expect(alertText()).toContain('Could not load the map.'));

    engine.offline = false;
    findButton(root, 'Try again')!.click();
    await vi.waitFor(() => expect(engine.maps).toHaveLength(1));
    expect(alertText()).toBeNull();
  });

  it('says nothing of a flaw in a style that is drawn all the same', async () => {
    const map = await start();
    map.finishStyle();
    map.fire('error', { error: new Error('layers.road: unknown property "foo"') });
    expect(alertText()).toBeNull();
  });

  it('says when some of the style, such as its icons, could not be loaded', async () => {
    const map = await start();
    map.finishStyle();
    map.fire('error', { error: Object.assign(new Error('AJAXError'), { status: 0, url: '/sprite.json' }) });
    expect(alertText()).toContain('Some of the map could not be loaded.');
  });

  it.each(['before', 'after'])('says when the worker failed %s the style loaded, and starts a new map on Try again', async (when) => {
    const map = await start();
    const steps = [() => map.finishStyle(), () => engine.failWorkers()];
    (when === 'before' ? steps.reverse() : steps).forEach((step) => step());
    expect(alertText()).toContain('Could not load the map.');

    findButton(root, 'Try again')!.click();
    await vi.waitFor(() => expect(engine.maps).toHaveLength(2));
    expect(map.removed).toBe(true);
    engine.maps[1].finishStyle();
    expect(alertText()).toBeNull();
    expect([...engine.maps[1].sources.keys()]).toEqual(['kapwa-places']);
  });

  it('draws every map again on Try again on one of them, after the worker they share failed', async () => {
    const first = await start();
    first.finishStyle();
    const firstRoot = root;
    const secondFixture = TestBed.createComponent(Host);
    TestBed.tick();
    await vi.waitFor(() => expect(engine.maps).toHaveLength(2));
    engine.maps[1].finishStyle();
    engine.failWorkers();
    expect(alertText()).toContain('Could not load the map.');

    findButton(secondFixture.nativeElement as HTMLElement, 'Try again')!.click();
    await vi.waitFor(() => expect(engine.maps).toHaveLength(3));
    expect(engine.workersFailed).toBe(false);
    engine.maps[2].finishStyle();
    expect(secondFixture.nativeElement.querySelector('[hlmAlert]')).toBeNull();
    // The first map is kept, and MapLibre loads its style anew.
    first.finishStyle();
    expect(first.removed).toBe(false);
    expect([...first.sources.keys()]).toEqual(['kapwa-places']);
    TestBed.tick();
    expect(firstRoot.querySelector('[hlmAlert]')).toBeNull();
  });

  it('gives a map opened after the worker failed under another one a worker that works', async () => {
    (await start()).finishStyle();
    engine.failWorkers();
    TestBed.createComponent(Host);
    TestBed.tick();
    await vi.waitFor(() => expect(engine.maps).toHaveLength(2));
    expect(engine.workersFailed).toBe(false);
  });

  it('draws in the theme chosen while the map code was loading', async () => {
    draw();
    TestBed.inject(AppTheme).choose('dark');
    TestBed.tick();
    await vi.waitFor(() => expect(engine.maps).toHaveLength(1));
    await fixture.whenStable();
    expect(engine.maps).toHaveLength(1);
    expect(engine.maps[0].styles).toEqual(['/styles/dark.json']);
  });

  it('starts no map once the page has been left', async () => {
    draw();
    fixture.destroy();
    await new Promise((resolve) => setTimeout(resolve));
    expect(engine.maps).toHaveLength(0);
  });

  it('puts new sources in place of the old ones and closes the popup', async () => {
    const map = await start();
    map.finishStyle();
    map.under = [{ layer: { id: 'kapwa-pins' }, properties: { name: 'Lyon' }, geometry: { type: 'Point', coordinates: [4.8357, 45.764] } }];
    map.fire('click', { point: { x: 1, y: 1 }, lngLat: { lng: 0, lat: 0 } });

    const next = places('Paris');
    fixture.componentInstance.sources.set(next);
    TestBed.tick();
    expect(map.sources.get('kapwa-places')).toBe(next['kapwa-places']);
    expect([...map.layers.keys()]).toEqual(['kapwa-pins']);
    expect(engine.popups[0].open).toBe(false);
  });

  it('leaves a source that is the same on the map, with its popup and its layers in order', async () => {
    const map = await start();
    map.finishStyle();
    map.under = [{ layer: { id: 'kapwa-pins' }, properties: { name: 'Lyon' }, geometry: { type: 'Point', coordinates: [4.8357, 45.764] } }];
    map.fire('click', { point: { x: 1, y: 1 }, lngLat: { lng: 0, lat: 0 } });

    const { sources, layers } = fixture.componentInstance;
    const removed = vi.spyOn(map, 'removeSource');
    sources.set({ ...sources(), 'kapwa-chosen': places('Paris')['kapwa-places'] });
    layers.set([{ id: 'kapwa-chosen', type: 'circle', source: 'kapwa-chosen' }, ...layers()]);
    TestBed.tick();
    expect(removed).not.toHaveBeenCalled();
    expect([...map.sources.keys()]).toEqual(['kapwa-places', 'kapwa-chosen']);
    expect([...map.layers.keys()]).toEqual(['kapwa-chosen', 'kapwa-pins']);
    expect(engine.popups[0].open).toBe(true);

    fixture.componentInstance.camera.set({ center: paris, zoom: 8 });
    TestBed.tick();
    expect(engine.popups[0].open).toBe(false);
  });

  it('moves in to where a cluster comes apart when it is clicked', async () => {
    const map = await start();
    map.finishStyle();
    map.under = [{ layer: { id: 'kapwa-pins' }, properties: { cluster: true, cluster_id: 3 }, geometry: { type: 'Point', coordinates: [4.8357, 45.764] } }];
    map.fire('click', { point: { x: 1, y: 1 }, lngLat: { lng: 0, lat: 0 } });
    await vi.waitFor(() => expect(map.moves).toEqual([{ center: [4.8357, 45.764], zoom: 9 }]));
    expect(fixture.componentInstance.features).toEqual([]);
    expect(engine.popups).toEqual([]);
  });

  it('offers the choices of a popup as buttons, their words as plain text', async () => {
    const map = await start();
    map.finishStyle();
    const name = '<img src=x onerror=alert(1)>';
    const pick = vi.fn();
    fixture.componentInstance.choices = [{ label: name, detail: '1 fact here', pick }];
    map.under = [{ layer: { id: 'kapwa-pins' }, properties: { name: 'Lyon' }, geometry: { type: 'Point', coordinates: [4.8357, 45.764] } }];
    map.fire('click', { point: { x: 1, y: 1 }, lngLat: { lng: 0, lat: 0 } });
    const content = engine.popups[0].content as HTMLElement;
    const button = content.querySelector('button')!;
    expect(content.querySelector('img')).toBeNull();
    expect(Array.from(button.children, (line) => line.textContent)).toEqual([name, '1 fact here']);
    button.click();
    expect(pick).toHaveBeenCalledOnce();
  });

  it('tells a click on a feature from one on the map itself', async () => {
    const map = await start();
    map.finishStyle();
    map.fire('click', { point: { x: 1, y: 1 }, lngLat: { lng: 2.5, lat: 47 } });
    expect(fixture.componentInstance.clicked).toEqual([{ latitude: 47, longitude: 2.5 }]);
    expect(fixture.componentInstance.features).toEqual([]);

    // Samoa, on the copy of the world to the right of the first one.
    map.fire('click', { point: { x: 1, y: 1 }, lngLat: { lng: 188.25, lat: -13.75 } });
    expect(fixture.componentInstance.clicked.pop()).toEqual({ latitude: -13.75, longitude: -171.75 });

    map.under = [{ layer: { id: 'kapwa-pins' }, properties: { name: 'Lyon' }, geometry: { type: 'Point', coordinates: [4.8357, 45.764] } }];
    map.fire('mousemove', { point: { x: 1, y: 1 } });
    expect(map.canvas.style.cursor).toBe('pointer');
    map.fire('click', { point: { x: 1, y: 1 }, lngLat: { lng: 4.9, lat: 45.8 } });
    expect(fixture.componentInstance.features).toEqual([{ layerId: 'kapwa-pins', properties: { name: 'Lyon' }, point: lyon }]);
    expect(fixture.componentInstance.clicked).toHaveLength(1);
  });

  it('tells when the pointer is over a feature and when it has left it', async () => {
    const map = await start();
    map.finishStyle();
    const { hovered } = fixture.componentInstance;
    map.fire('mousemove', { point: { x: 1, y: 1 } });
    expect(hovered).toEqual([]);

    const lyonPin = { layer: { id: 'kapwa-pins' }, properties: { name: 'Lyon' }, geometry: { type: 'Point', coordinates: [4.8357, 45.764] } };
    map.under = [lyonPin];
    map.fire('mousemove', { point: { x: 1, y: 1 } });
    map.under = [];
    map.fire('mousemove', { point: { x: 1, y: 1 } });
    map.fire('mousemove', { point: { x: 1, y: 1 } });
    expect(hovered).toEqual([{ layerId: 'kapwa-pins', properties: { name: 'Lyon' }, point: lyon }, null]);
    expect(map.canvas.style.cursor).toBe('');

    map.under = [lyonPin];
    map.fire('mousemove', { point: { x: 1, y: 1 } });
    map.fire('mouseout');
    expect(hovered).toHaveLength(4);
    expect(hovered[3]).toBeNull();
  });

  it('is named as its label says, also when that changes', async () => {
    const map = await start();
    expect(map.options.locale).toEqual({ 'Map.Title': 'Places' });
    fixture.componentInstance.label.set('Lyon');
    TestBed.tick();
    expect(map.canvas.getAttribute('aria-label')).toBe('Lyon');
  });

  it('looks where the camera says, and moves when it changes', async () => {
    const map = await start();
    expect(map.options).toMatchObject({ center: [4.8357, 45.764], zoom: 8 });

    fixture.componentInstance.camera.set({ fit: [lyon, paris] });
    TestBed.tick();
    expect(map.moves).toEqual([[[2.3522, 45.764], [4.8357, 48.8566]]]);
  });

  it('looks across the 180° meridian when the points are closer together that way', async () => {
    const map = await start();
    const suva = { latitude: -18.14, longitude: 178.44 };
    const taveuni = { latitude: -16.85, longitude: -179.75 };
    fixture.componentInstance.camera.set({ fit: [taveuni, suva] });
    TestBed.tick();
    fixture.componentInstance.camera.set({ fit: [lyon, { latitude: 40.7, longitude: -74 }, { latitude: 35.7, longitude: 139.7 }] });
    TestBed.tick();
    expect(map.moves).toEqual([
      [[178.44, -18.14], [180.25, -16.85]],
      [[-74, 35.7], [139.7, 45.764]],
    ]);
  });
});
