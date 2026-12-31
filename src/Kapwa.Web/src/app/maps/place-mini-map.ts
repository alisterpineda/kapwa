import { Component, computed, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { PlacePageView } from '../core/models';
import { pointOf } from '../places/coordinates';
import { MapCamera, MapCanvas, MapFeature, MapLayer, MapPopupContent, MapSources } from './map-canvas';
import { MapPin, pinPaint, pinSource, zoomForDepth } from './map-pins';

/** A small map of a place and the places directly in it, those of them that have coordinates. */
@Component({
  selector: 'app-place-mini-map',
  imports: [MapCanvas, RouterLink],
  host: { class: 'block' },
  template: `
    <section class="space-y-3" aria-labelledby="place-map-heading">
      <header class="flex items-center justify-between gap-2">
        <h2 id="place-map-heading" class="text-sm font-semibold">Map</h2>
        <a class="text-xs text-muted-foreground no-underline hover:underline" routerLink="/places/map" [queryParams]="{ place: place().id }">Show on map</a>
      </header>
      <div class="h-56 overflow-hidden rounded-md border">
        <app-map-canvas [label]="'Map of ' + place().untrusted.name" [camera]="camera()" [sources]="sources()" [layers]="layers" [popup]="popup" />
      </div>
    </section>
  `,
})
export class PlaceMiniMap {
  readonly place = input.required<PlacePageView>();

  /** The place's own pin comes last, so it lies over those of the places in it. */
  private readonly pins = computed<MapPin[]>(() => {
    const place = this.place();
    return [...place.children.map((child) => ({ of: child, own: false })), { of: place, own: true }].flatMap(({ of, own }) => {
      const point = pointOf(of);
      return point ? { point, properties: { name: of.untrusted.name, own } } : [];
    });
  });

  protected readonly camera = computed<MapCamera>(() => {
    const pins = this.pins();
    if (pins.length !== 1) {
      return { fit: pins.map((pin) => pin.point) };
    }
    const [{ point, properties }] = pins;
    const depth = this.place().ancestors.length + (properties?.['own'] ? 0 : 1);
    return { center: point, zoom: zoomForDepth(depth) };
  });

  protected readonly sources = computed<MapSources>(() => ({ 'kapwa-places': pinSource(this.pins()) }));

  protected readonly layers: readonly MapLayer[] = [
    { id: 'kapwa-pins', type: 'circle', source: 'kapwa-places', paint: { ...pinPaint, 'circle-radius': ['case', ['get', 'own'], 8, 5] } },
  ];

  protected readonly popup = (feature: MapFeature): MapPopupContent => ({ title: String(feature.properties['name']) });
}
