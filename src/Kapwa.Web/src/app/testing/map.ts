import { Injectable } from '@angular/core';
import type { Map as MapLibreMap, MapOptions, Popup } from 'maplibre-gl';
import { AdminMapsView } from '../core/models';
import { MAP_ENGINE, MapEngine, MapLibrary } from '../maps/map-engine';

/** A map as a spec sees it: what was put on it, and the events MapLibre would fire, which the spec fires by hand. */
export class FakeMap {
  /** The addresses of the styles it was given, in order. */
  readonly styles: string[];
  readonly sources = new Map<string, unknown>();
  /** From the bottom up, as they are drawn. */
  readonly layers = new Map<string, unknown>();
  /** Where the camera was sent since the map started, in order. */
  readonly moves: unknown[] = [];
  readonly canvas = document.createElement('canvas');
  removed = false;
  /** What is drawn under the pointer, as MapLibre would find it. */
  under: { layer: { id: string }; properties: Record<string, unknown>; geometry: unknown }[] = [];
  private readonly handlers = new Map<string, ((event: unknown) => void)[]>();

  constructor(
    readonly options: MapOptions,
    /** Says that the worker behind the map failed, or that there is a new one. */
    readonly onWorkers: (working: boolean) => void,
  ) {
    this.styles = [options.style as string];
  }

  on(type: string, handler: (event: unknown) => void): this {
    this.handlers.set(type, [...(this.handlers.get(type) ?? []), handler]);
    return this;
  }

  fire(type: string, event: object = {}): void {
    this.handlers.get(type)?.forEach((handler) => handler(event));
  }

  /** The style asked for last has loaded. */
  finishStyle(): void {
    this.fire('style.load');
  }

  /** Drops everything put on the map, as MapLibre does. */
  setStyle(url: string): this {
    this.styles.push(url);
    this.sources.clear();
    this.layers.clear();
    return this;
  }

  addSource(id: string, source: unknown): this {
    this.sources.set(id, source);
    return this;
  }

  removeSource(id: string): this {
    this.sources.delete(id);
    return this;
  }

  /** Every cluster comes apart at zoom level 9. */
  getSource(id: string): unknown {
    return this.sources.has(id) ? { getClusterExpansionZoom: async () => 9 } : undefined;
  }

  addLayer(layer: { id: string }, beforeId?: string): this {
    const above = [...this.layers.keys()].indexOf(beforeId ?? '');
    const layers = [...this.layers];
    layers.splice(above < 0 ? layers.length : above, 0, [layer.id, layer]);
    this.layers.clear();
    layers.forEach(([key, value]) => this.layers.set(key, value));
    return this;
  }

  removeLayer(id: string): this {
    this.layers.delete(id);
    return this;
  }

  queryRenderedFeatures(_point: unknown, options: { layers: string[] }): unknown[] {
    return this.under.filter((feature) => options.layers.includes(feature.layer.id) && this.layers.has(feature.layer.id));
  }

  getCanvas(): HTMLCanvasElement {
    return this.canvas;
  }

  easeTo(options: unknown): this {
    this.moves.push(options);
    return this;
  }

  fitBounds(bounds: unknown): this {
    this.moves.push(bounds);
    return this;
  }

  remove(): void {
    this.removed = true;
  }
}

/** A popup as a spec sees it. It takes DOM content alone, so one built from HTML text fails the spec. */
export class FakePopup {
  at: unknown = null;
  content: Node | null = null;
  open = false;

  setLngLat(at: unknown): this {
    this.at = at;
    return this;
  }

  setDOMContent(content: Node): this {
    this.content = content;
    return this;
  }

  addTo(): this {
    this.open = true;
    return this;
  }

  remove(): this {
    this.open = false;
    return this;
  }
}

/** Stands in for MapLibre in specs, which have no WebGL to draw with, and keeps what was made with it. */
@Injectable()
export class FakeMapEngine implements MapEngine {
  /** Whether the browser is said to draw maps. */
  webGl = true;
  /** Whether the next loads of the map code fail. */
  offline = false;
  /** How often the map code was asked for. */
  loads = 0;
  readonly maps: FakeMap[] = [];
  readonly popups: FakePopup[] = [];
  /** Whether the worker the maps share is one that failed, with which a map draws nothing. */
  workersFailed = false;

  /** The worker the maps share could not be loaded, or broke. */
  failWorkers(): void {
    this.workersFailed = true;
    this.tellMaps(false);
  }

  /** As in MapLibre, the maps there are share one worker, which goes with the last of them. */
  private get drawnMaps(): FakeMap[] {
    return this.maps.filter((map) => !map.removed);
  }

  private tellMaps(working: boolean): void {
    this.drawnMaps.forEach((map) => map.onWorkers(working));
  }

  supported(): boolean {
    return this.webGl;
  }

  async load(): Promise<MapLibrary> {
    this.loads++;
    if (this.offline) {
      throw new Error('offline');
    }
    return {
      reviveWorkers: async () => {
        if (this.workersFailed && this.drawnMaps.length > 0) {
          this.workersFailed = false;
          this.tellMaps(true);
        }
      },
      createMap: (options, onWorkers) => {
        this.workersFailed &&= this.drawnMaps.length > 0;
        const map = new FakeMap(options, onWorkers);
        this.maps.push(map);
        return map as unknown as MapLibreMap;
      },
      createPopup: () => {
        const popup = new FakePopup();
        this.popups.push(popup);
        return popup as unknown as Popup;
      },
    };
  }
}

/** Providers that swap MapLibre for a `FakeMapEngine`, which `TestBed.inject(FakeMapEngine)` returns. */
export function provideFakeMapEngine() {
  return [FakeMapEngine, { provide: MAP_ENGINE, useExisting: FakeMapEngine }];
}

/** The map styles that Admin › System offers in one click. */
export const openFreeMap = {
  openFreeMapLightStyleUrl: 'https://tiles.openfreemap.org/styles/positron',
  openFreeMapDarkStyleUrl: 'https://tiles.openfreemap.org/styles/dark',
};

/** The map settings of an instance whose admin has set none, as Admin › System reads them. */
export const noMaps: AdminMapsView = { enabled: false, lightStyleUrl: null, darkStyleUrl: null, styleUrlMax: 500, ...openFreeMap, defaults: { enabled: false, lightStyleUrl: null, darkStyleUrl: null } };
