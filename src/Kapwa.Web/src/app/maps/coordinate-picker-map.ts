import { Component, computed, input, output, untracked } from '@angular/core';
import { MapCamera, MapCanvas, MapLayer, MapPoint, MapSources } from './map-canvas';
import { pinPaint, pinSource } from './map-pins';

/** A map to pick a point on: a click puts the pin there. */
@Component({
  selector: 'app-coordinate-picker-map',
  imports: [MapCanvas],
  host: { class: 'block space-y-2' },
  template: `
    <div class="h-64 overflow-hidden rounded-md border">
      <app-map-canvas
        label="Map to pick coordinates on"
        [camera]="camera()"
        [sources]="sources()"
        [layers]="layers"
        [clickableLayers]="[]"
        (clicked)="pick($event)"
      />
    </div>
    <p class="text-sm text-muted-foreground">Click the map to place the pin.</p>
  `,
})
export class CoordinatePickerMap {
  /** Where the pin is, or null for no pin. */
  readonly point = input.required<MapPoint | null>();
  /** Fires with the point clicked, to six decimals, which is as many as a place keeps. */
  readonly picked = output<MapPoint>();

  /** Looks at the pin there is when the map opens, and then stays where the user moves it. */
  protected readonly camera = computed<MapCamera>(() => {
    const point = untracked(this.point);
    return { fit: point ? [point] : [] };
  });

  protected readonly sources = computed<MapSources>(() => {
    const point = this.point();
    return { 'kapwa-pin': pinSource(point ? [{ point }] : []) };
  });

  protected readonly layers: readonly MapLayer[] = [
    { id: 'kapwa-pin', type: 'circle', source: 'kapwa-pin', paint: { ...pinPaint, 'circle-radius': 8 } },
  ];

  protected pick({ latitude, longitude }: MapPoint): void {
    this.picked.emit({ latitude: sixDecimals(latitude), longitude: sixDecimals(longitude) });
  }
}

function sixDecimals(degrees: number): number {
  return Number(degrees.toFixed(6));
}
