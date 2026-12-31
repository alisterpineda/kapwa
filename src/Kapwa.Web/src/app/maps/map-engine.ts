import { DOCUMENT, InjectionToken, inject } from '@angular/core';
import type { Map as MapLibreMap, MapOptions, Popup, PopupOptions } from 'maplibre-gl';
import { pmtilesTiles } from './pmtiles-tiles';

/** What draws the maps, once its code has loaded. */
export interface MapLibrary {
  /**
   * Starts a map in its container. Throws when the browser gives it nothing to draw on. All maps share one worker, which
   * reads the tiles and pins. `onWorkers` is called with false when it could not be loaded or broke, which leaves the maps
   * blank, and with true when there is a new one, for which each map then loads its style again.
   */
  createMap(options: MapOptions, onWorkers: (working: boolean) => void): MapLibreMap;
  /** Starts a new worker in place of one that failed and that a map on the page still holds, so that a map created next draws. */
  reviveWorkers(): Promise<void>;
  createPopup(options: PopupOptions): Popup;
}

/** Where pages get maps from: MapLibre in a browser, and a stand-in in specs, where nothing can be drawn. */
export interface MapEngine {
  /** Whether this browser can draw maps, asked before any map code is loaded. */
  supported(): boolean;
  /** Loads the map code and its stylesheet, once for the whole app. A failure is not kept, so it can be asked for again. */
  load(): Promise<MapLibrary>;
}

export const MAP_ENGINE = new InjectionToken<MapEngine>('MAP_ENGINE', {
  providedIn: 'root',
  factory: () => new MapLibreEngine(inject(DOCUMENT)),
});

/** Where the build puts MapLibre's stylesheet and worker, as `angular.json` says, under the page's base address. */
const filesFolder = 'maplibre/';

class MapLibreEngine implements MapEngine {
  private loading: Promise<MapLibrary> | null = null;

  constructor(private readonly document: Document) {}

  supported(): boolean {
    try {
      return this.document.createElement('canvas').getContext('webgl2') !== null;
    } catch {
      return false;
    }
  }

  load(): Promise<MapLibrary> {
    this.loading ??= this.loadOnce().catch((error: unknown) => {
      this.loading = null;
      throw error;
    });
    return this.loading;
  }

  private async loadOnce(): Promise<MapLibrary> {
    const [maplibre, { Protocol }] = await Promise.all([import('maplibre-gl'), import('pmtiles')]);
    // The files keep their names from one version to the next, so the version is asked for, not a copy the browser kept.
    const file = (name: string) => new URL(`${filesFolder}${name}?v=${maplibre.getVersion()}`, this.document.baseURI).href;
    await this.loadStylesheet(file('maplibre-gl.css'));
    // MapLibre looks for its worker beside its own script, which the build has put in a chunk of another name.
    maplibre.setWorkerUrl(file('maplibre-gl-worker.mjs'));
    maplibre.addProtocol('pmtiles', pmtilesTiles(new Protocol()));
    const workers = maplibre.getGlobalDispatcher();
    let failed = false;
    workers.on('error', () => (failed = true));
    workers.on('workerscreate', () => (failed = false));
    return {
      // Asked of a worker that is still loading, MapLibre takes its silence for a failure and starts it over.
      reviveWorkers: async () => {
        if (failed) {
          await workers.ensureWorkers();
        }
      },
      createMap: (options, onWorkers) => {
        const map = new maplibre.Map({
          ...options,
          // The page a map is on is nobody else's concern.
          transformRequest: (url) => ({ url, referrerPolicy: 'no-referrer' }),
        });
        // A map reports a failed worker as it does a flaw in its style. The dispatcher reports nothing else.
        const changes = [workers.on('error', () => onWorkers(false)), workers.on('workerscreate', () => onWorkers(true))];
        map.on('remove', () => changes.forEach((change) => change.unsubscribe()));
        map.addControl(new maplibre.NavigationControl());
        return map;
      },
      createPopup: (options) => new maplibre.Popup(options),
    };
  }

  private loadStylesheet(href: string): Promise<void> {
    return new Promise((resolve, reject) => {
      const link = this.document.createElement('link');
      link.rel = 'stylesheet';
      link.href = href;
      link.onload = () => resolve();
      link.onerror = () => {
        link.remove();
        reject(new Error(`Could not load ${href}.`));
      };
      this.document.head.append(link);
    });
  }
}
