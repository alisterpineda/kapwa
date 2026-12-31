import { Component, DestroyRef, ElementRef, computed, effect, inject, input, output, signal, untracked, viewChild } from '@angular/core';
import { HlmAlertImports } from '@spartan-ng/helm/alert';
import { HlmButton, buttonVariants } from '@spartan-ng/helm/button';
import { hlm } from '@spartan-ng/helm/utils';
import type {
  ErrorEvent as MapErrorEvent,
  GeoJSONSource,
  GeoJSONSourceSpecification,
  LayerSpecification,
  LngLatBoundsLike,
  LngLatLike,
  Map as MapLibreMap,
  MapMouseEvent,
  Popup,
} from 'maplibre-gl';
import { Site } from '../core/site';
import { AppTheme } from '../core/theme';
import { MAP_ENGINE, MapLibrary } from './map-engine';

export interface MapPoint {
  latitude: number;
  longitude: number;
}

/** Where a map looks: at a point from a zoom level, or so that every point of `fit` shows. No points show the whole world. */
export type MapCamera = { center: MapPoint; zoom: number } | { fit: readonly MapPoint[] };

/** The ID of a page's own source or layer, told by its start from any in the style, which has sources and layers of its own. */
type OwnId = `kapwa-${string}`;

/** What a page puts on a map, by the ID its layers name it by. */
export type MapSources = Readonly<Record<OwnId, GeoJSONSourceSpecification>>;

export type MapLayer = LayerSpecification & { id: OwnId };

/** Something of the page's own drawn on the map, such as a pin. */
export interface MapFeature {
  layerId: string;
  properties: Record<string, unknown>;
  point: MapPoint;
}

/** What a popup says. All of it is shown as plain text, whatever it holds. */
export interface MapPopupContent {
  title: string;
  lines?: readonly string[];
  /** Things to pick from, below the lines, as when several pins lie one over the other. */
  choices?: readonly MapPopupChoice[];
}

export interface MapPopupChoice {
  label: string;
  /** A line of its own under the label. */
  detail?: string;
  pick: () => void;
}

const wholeWorld: MapCamera = { center: { latitude: 0, longitude: 0 }, zoom: 1 };

/**
 * How points are fitted: never closer than a town, and with room around them for the pins, the buttons on the right, and
 * the credits at the bottom, which take three lines on a small map until it is moved.
 */
const fitOptions = { padding: { top: 40, right: 56, bottom: 88, left: 40 }, maxZoom: 12 };

/** MapLibre's stylesheet, which comes after the app's, makes popups white in either theme. */
const popupClasses = [
  '[&_.maplibregl-popup-content]:bg-popover!',
  '[&_.maplibregl-popup-content]:text-popover-foreground!',
  '[&_.maplibregl-popup-tip]:hidden!',
].join(' ');

/**
 * A map in the style an admin chose on the System page, the light or the dark one as the theme shown is, with a page's own
 * sources and layers over it. It fills its host, which the page gives a height. The page shows it only while maps are on,
 * and says the same things in text beside it, since what is drawn on a map cannot be read out.
 */
@Component({
  selector: 'app-map-canvas',
  imports: [HlmAlertImports, HlmButton],
  host: { class: 'bg-muted relative block size-full overflow-hidden' },
  template: `
    <div #container class="size-full" [hidden]="failure() === 'unsupported'"></div>
    @if (failure(); as why) {
      <div class="absolute top-3 right-14 left-3">
        <div hlmAlert>
          @if (why === 'unsupported') {
            <p hlmAlertDescription>This browser can't draw maps. They need WebGL 2, which it lacks or has turned off.</p>
          } @else {
            <p hlmAlertDescription>{{ why === 'partial' ? 'Some of the map could not be loaded.' : 'Could not load the map.' }}</p>
            <div hlmAlertAction>
              <button hlmBtn variant="outline" size="xs" type="button" (click)="retry()">Try again</button>
            </div>
          }
        </div>
      </div>
    }
  `,
})
export class MapCanvas {
  private readonly engine = inject(MAP_ENGINE);
  private readonly site = inject(Site);
  private readonly theme = inject(AppTheme);

  /** What the map is of, for a screen reader. */
  readonly label = input.required<string>();
  readonly camera = input<MapCamera>(wholeWorld);
  /** A source that is the same object as before stays on the map as it is, with the popup of a feature of it. */
  readonly sources = input<MapSources>({});
  /**
   * The layers that draw the sources, from the bottom up. A click on a cluster of a clustered source moves the map in to
   * where the cluster comes apart, and tells the page nothing.
   */
  readonly layers = input<readonly MapLayer[]>([]);
  /** What the popup of a clicked feature says, or null for none. */
  readonly popup = input<(feature: MapFeature) => MapPopupContent | null>(() => null);
  /** The IDs of the layers whose features take clicks, or null for all of them. A click goes through the others to what is under them. */
  readonly clickableLayers = input<readonly string[] | null>(null);
  /** Fires with the point clicked, when nothing of the page's own that takes clicks is drawn there. */
  readonly clicked = output<MapPoint>();
  readonly featureClicked = output<MapFeature>();
  /** Fires as the pointer moves over a feature that takes clicks, and with null once it is over none. */
  readonly featureHovered = output<MapFeature | null>();

  /**
   * Why the map or part of it is missing, or null: the browser cannot draw maps, the map code or the style could not be
   * loaded, or some of the tiles or icons could not.
   */
  protected readonly failure = signal<'unsupported' | 'unloaded' | 'partial' | null>(null);

  private readonly container = viewChild<ElementRef<HTMLElement>>('container');
  private readonly style = computed(() => {
    const { lightStyleUrl, darkStyleUrl } = this.site.maps();
    return this.theme.dark() ? darkStyleUrl : lightStyleUrl;
  });

  private library: MapLibrary | null = null;
  private map: MapLibreMap | null = null;
  private starting = false;
  private destroyed = false;
  /** Whether the style asked for last has loaded, before which nothing can be put on the map. */
  private styleLoaded = false;
  /** Whether the worker the maps share failed, after which nothing is drawn until there is a new one. */
  private workersFailed = false;
  /** Whether the pointer was last over a feature that takes clicks. */
  private hovering = false;
  private drawn: { sources: MapSources; layers: readonly MapLayer[] } = { sources: {}, layers: [] };
  /** The popup opened last and the source its feature is of. */
  private shownPopup: { popup: Popup; of: GeoJSONSourceSpecification | undefined } | null = null;

  constructor() {
    effect(() => {
      if (this.style() && this.container()) {
        untracked(() => this.showStyle());
      }
    });
    effect(() => {
      const sources = this.sources();
      this.layers();
      untracked(() => {
        if (this.shownPopup && !Object.values(sources).some((source) => source === this.shownPopup?.of)) {
          this.closePopup();
        }
        this.drawOverlay();
      });
    });
    effect(() => {
      const camera = this.camera();
      untracked(() => {
        this.closePopup();
        this.moveTo(camera);
      });
    });
    effect(() => {
      const label = this.label();
      untracked(() => this.map?.getCanvas().setAttribute('aria-label', label));
    });
    inject(DestroyRef).onDestroy(() => {
      this.destroyed = true;
      this.map?.remove();
    });
  }

  protected retry(): void {
    this.showStyle();
  }

  /** Draws the map in the style of the theme shown, starting it if there is none yet. */
  private showStyle(): void {
    if (this.workersFailed) {
      this.map?.remove();
      this.map = null;
      this.workersFailed = false;
      this.forgetDrawn();
    }
    if (!this.map) {
      void this.start();
      return;
    }
    this.failure.set(null);
    // The new style replaces the old one with everything on it. Without `diff: false` MapLibre may turn one into the other
    // piece by piece, which drops the page's own layers and never says that it is done.
    this.forgetDrawn();
    this.map.setStyle(this.style(), { diff: false });
  }

  private forgetDrawn(): void {
    this.styleLoaded = false;
    this.drawn = { sources: {}, layers: [] };
  }

  private async start(): Promise<void> {
    // A map being started takes the style there is by then.
    if (this.starting) {
      return;
    }
    this.failure.set(null);
    if (!this.engine.supported()) {
      this.failure.set('unsupported');
      return;
    }
    this.starting = true;
    try {
      this.library = await this.engine.load();
      await this.library.reviveWorkers();
    } catch {
      this.failure.set('unloaded');
      return;
    } finally {
      this.starting = false;
    }
    if (!this.destroyed) {
      this.createMap(this.library);
    }
  }

  private createMap(library: MapLibrary): void {
    const style = this.style();
    if (!style) {
      // Maps were turned off while the map code loaded.
      return;
    }
    const camera = this.camera();
    let map: MapLibreMap;
    try {
      map = library.createMap(
        {
          container: this.container()!.nativeElement,
          style,
          locale: { 'Map.Title': this.label() },
          ...('zoom' in camera
            ? { center: lngLat(camera.center), zoom: camera.zoom }
            : { bounds: boundsOf(camera.fit), fitBoundsOptions: fitOptions }),
        },
        (working) => this.onWorkers(working),
      );
    } catch {
      // The browser has WebGL 2 but gives the map none, as when the graphics driver is blocked.
      this.failure.set('unsupported');
      return;
    }
    this.map = map;
    map.on('style.load', () => {
      this.styleLoaded = true;
      if (!this.workersFailed) {
        this.failure.set(null);
      }
      this.drawOverlay();
    });
    map.on('error', (event) => this.onError(event));
    // These stay on the map when its style changes, so unlike the layers they are put on it once.
    map.on('click', (event) => this.onClick(event));
    map.on('mousemove', (event) => this.onHover(this.featureAt(event)));
    map.on('mouseout', () => this.onHover(null));
  }

  private onWorkers(working: boolean): void {
    if (!working) {
      this.workersFailed = true;
      this.failure.set('unloaded');
    } else if (this.workersFailed) {
      // Another map had it started. MapLibre now loads the style again with all that was on it, and says when it is done.
      this.workersFailed = false;
      this.styleLoaded = false;
    }
  }

  /** Puts the page's sources and layers on the map, in place of those put there before that have changed. */
  private drawOverlay(): void {
    const map = this.map;
    if (!map || !this.styleLoaded) {
      return;
    }
    const [before, next] = [this.drawn, { sources: this.sources(), layers: this.layers() }];
    const changed = (id: string) => sourceIn(before.sources, id) !== sourceIn(next.sources, id);
    const stays = (layer: MapLayer) => before.layers.includes(layer) && next.layers.includes(layer) && !changed(sourceIdOf(layer));
    before.layers.filter((layer) => !stays(layer)).forEach((layer) => map.removeLayer(layer.id));
    Object.keys(before.sources).filter(changed).forEach((id) => map.removeSource(id));
    Object.entries(next.sources).filter(([id]) => changed(id)).forEach(([id, source]) => map.addSource(id, source));
    // From the top down, each new layer under the one above it.
    next.layers.reduceRight<string | undefined>((above, layer) => {
      if (!stays(layer)) {
        map.addLayer(layer, above);
      }
      return layer.id;
    }, undefined);
    this.drawn = next;
  }

  private closePopup(): void {
    this.shownPopup?.popup.remove();
    this.shownPopup = null;
  }

  private moveTo(camera: MapCamera): void {
    if ('zoom' in camera) {
      this.map?.easeTo({ center: lngLat(camera.center), zoom: camera.zoom });
    } else {
      const bounds = boundsOf(camera.fit);
      if (bounds) {
        this.map?.fitBounds(bounds, fitOptions);
      }
    }
  }

  private onError(event: MapErrorEvent & { sourceId?: string }): void {
    if (!this.styleLoaded) {
      this.failure.set('unloaded');
    } else if (!this.workersFailed && (event.sourceId !== undefined || 'status' in event.error)) {
      // A source's tiles, or a request that failed, such as for the style's icons. Any other error is a flaw in the style,
      // which is drawn without the part at fault.
      this.failure.set('partial');
    }
  }

  private onHover(feature: MapFeature | null): void {
    if (this.map) {
      this.map.getCanvas().style.cursor = feature ? 'pointer' : '';
    }
    if (feature || this.hovering) {
      this.hovering = feature !== null;
      this.featureHovered.emit(feature);
    }
  }

  private onClick(event: MapMouseEvent): void {
    this.closePopup();
    const feature = this.featureAt(event);
    if (!feature) {
      this.clicked.emit(mapPoint(event.lngLat.lng, event.lngLat.lat));
      return;
    }
    const sourceId = sourceIdOf(this.drawn.layers.find((layer) => layer.id === feature.layerId));
    if (feature.properties['cluster']) {
      void this.openCluster(sourceId, feature);
      return;
    }
    this.featureClicked.emit(feature);
    const content = this.popup()(feature);
    if (content && this.library && this.map) {
      const popup = this.library
        .createPopup({ className: popupClasses, offset: 12 })
        .setLngLat(lngLat(feature.point))
        .setDOMContent(popupElement(content))
        .addTo(this.map);
      this.shownPopup = { popup, of: sourceIn(this.drawn.sources, sourceId) };
    }
  }

  /** Moves the map in to where the cluster comes apart into smaller ones or its pins. */
  private async openCluster(sourceId: string, { properties, point }: MapFeature): Promise<void> {
    const map = this.map;
    try {
      const zoom = await map?.getSource<GeoJSONSource>(sourceId)?.getClusterExpansionZoom(Number(properties['cluster_id']));
      if (zoom !== undefined && map === this.map && !this.destroyed) {
        map?.easeTo({ center: lngLat(point), zoom });
      }
    } catch {
      // The source changed since the click, and the cluster with it.
    }
  }

  /** The topmost feature of the page's own under the pointer, when they take clicks. */
  private featureAt({ point, lngLat: at }: Pick<MapMouseEvent, 'point' | 'lngLat'>): MapFeature | null {
    const clickable = this.clickableLayers();
    const layers = this.drawn.layers.map((layer) => layer.id).filter((id) => clickable?.includes(id) ?? true);
    if (!this.map || layers.length === 0) {
      return null;
    }
    const [feature] = this.map.queryRenderedFeatures(point, { layers });
    if (!feature) {
      return null;
    }
    const [longitude, latitude] = feature.geometry.type === 'Point' ? feature.geometry.coordinates : [at.lng, at.lat];
    return { layerId: feature.layer.id, properties: feature.properties, point: mapPoint(longitude, latitude) };
  }
}

function sourceIn(sources: MapSources, id: string): GeoJSONSourceSpecification | undefined {
  return (sources as Readonly<Record<string, GeoJSONSourceSpecification>>)[id];
}

/** The ID of the source the layer draws. */
function sourceIdOf(layer: MapLayer | undefined): string {
  return layer && 'source' in layer && typeof layer.source === 'string' ? layer.source : '';
}

/** The point, its longitude from -180 to 180 also where the map repeats the world to the side. */
function mapPoint(longitude: number, latitude: number): MapPoint {
  return { latitude, longitude: Math.abs(longitude) <= 180 ? longitude : longitude - 360 * Math.round(longitude / 360) };
}

function lngLat({ latitude, longitude }: MapPoint): LngLatLike & [number, number] {
  return [longitude, latitude];
}

/**
 * The smallest box around the points, from its south-west to its north-east corner, or undefined for no points. Its east
 * is above 180 when it lies across the 180° meridian.
 */
function boundsOf(points: readonly MapPoint[]): (LngLatBoundsLike & [[number, number], [number, number]]) | undefined {
  if (points.length === 0) {
    return undefined;
  }
  const latitudes = points.map((point) => point.latitude);
  const longitudes = points.map((point) => point.longitude).sort((a, b) => a - b);
  // The box leaves out the widest stretch with no point in it, which is the one over the meridian unless another is wider.
  let [west, east] = [longitudes[0], longitudes[longitudes.length - 1]];
  let widest = west + 360 - east;
  for (let i = 1; i < longitudes.length; i++) {
    const stretch = longitudes[i] - longitudes[i - 1];
    if (stretch > widest) {
      widest = stretch;
      [west, east] = [longitudes[i], longitudes[i - 1] + 360];
    }
  }
  return [
    [west, Math.min(...latitudes)],
    [east, Math.max(...latitudes)],
  ];
}

/** Built from text nodes alone, since names come from whoever writes to the tree and must not be read as HTML. */
function popupElement({ title, lines = [], choices = [] }: MapPopupContent): HTMLElement {
  const element = document.createElement('div');
  element.className = 'space-y-1 pr-4 text-sm';
  element.append(
    textElement('p', 'font-medium', title),
    ...lines.map((text) => textElement('p', 'text-muted-foreground', text)),
  );
  if (choices.length > 0) {
    const list = document.createElement('ul');
    list.className = '-mx-1.5 max-h-48 overflow-y-auto';
    for (const { label, detail, pick } of choices) {
      const button = document.createElement('button');
      button.type = 'button';
      button.className = hlm(buttonVariants({ variant: 'ghost', size: 'sm' }), 'h-auto w-full flex-col items-start gap-0 px-1.5 py-1 text-start whitespace-normal');
      button.append(textElement('span', '', label), ...(detail ? [textElement('span', 'text-muted-foreground text-xs font-normal', detail)] : []));
      button.addEventListener('click', pick);
      const item = document.createElement('li');
      item.append(button);
      list.append(item);
    }
    element.append(list);
  }
  return element;
}

function textElement(tag: 'p' | 'span', className: string, text: string): HTMLElement {
  const element = document.createElement(tag);
  element.className = className;
  element.textContent = text;
  return element;
}
