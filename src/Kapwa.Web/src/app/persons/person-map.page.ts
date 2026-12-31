import { Component, ElementRef, afterRenderEffect, computed, inject, linkedSignal, signal, untracked } from '@angular/core';
import { NgTemplateOutlet } from '@angular/common';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { provideIcons } from '@ng-icons/core';
import { lucideMapPinOff } from '@ng-icons/lucide';
import { HlmBadge } from '@spartan-ng/helm/badge';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmItemImports } from '@spartan-ng/helm/item';
import type { ExpressionSpecification } from 'maplibre-gl';
import { Subject } from 'rxjs';
import { ApiService } from '../core/api.service';
import { countText } from '../core/counts';
import { LoadFailed } from '../core/load-failed';
import { MissingRecord } from '../core/missing-record';
import { PageNotice } from '../core/page-notice';
import { loadMergeableByRoute, namePageWhenLoaded, readyValue } from '../core/route-load';
import { Site } from '../core/site';
import { MapCamera, MapCanvas, MapFeature, MapLayer, MapPopupContent, MapSources } from '../maps/map-canvas';
import { MapPin, chosenAt, exactPinPaint, pinFont, pinPaint, pinSource, zoomForDepth } from '../maps/map-pins';
import { MapsOffNotice } from '../maps/maps-off-notice';
import { relatedName } from './person-lines';
import { StopPin, StopRow, alternativeText, nothingToDraw, numberedTitle, pinKey, pinLabel, stopDate, stopDetails, stopPins, stopPlace, stopRows, stopTitle } from './person-map-lines';

/** A pin grows with its numbers, and one of undated stops alone has none. */
const pinRadius: ExpressionSpecification = ['step', ['length', ['get', 'label']], 7, 1, 11, 3, 14, 5, 19, 7, 24];

/**
 * From the bottom up: the mark around the pins of the chosen stop and of what is under the pointer, the white edges of the
 * pins, the pins, hollow where every stop is approximate, and their numbers. Where pins overlap, the one with the earliest
 * stop is on top, and the numbers it covers are left out. The white edges are under all the pins, so that close pins become
 * one purple shape: over each other, they would cover the pins and leave only white. A hollow pin keeps its purple edge,
 * without which close ones would be one white shape.
 */
const layers: readonly MapLayer[] = [
  {
    id: 'kapwa-marked',
    type: 'circle',
    source: 'kapwa-marked',
    paint: { 'circle-color': pinPaint['circle-color'], 'circle-opacity': 0.3, 'circle-radius': ['+', 9, pinRadius] },
  },
  {
    id: 'kapwa-pin-edges',
    type: 'circle',
    source: 'kapwa-pins',
    filter: ['get', 'exact'],
    paint: { 'circle-color': pinPaint['circle-stroke-color'], 'circle-radius': ['+', pinPaint['circle-stroke-width'], pinRadius] },
  },
  {
    id: 'kapwa-pins',
    type: 'circle',
    source: 'kapwa-pins',
    layout: { 'circle-sort-key': ['-', ['get', 'order']] },
    paint: {
      'circle-color': exactPinPaint.fill,
      'circle-stroke-color': pinPaint['circle-color'],
      'circle-stroke-width': ['case', ['get', 'exact'], 0, pinPaint['circle-stroke-width']],
      'circle-radius': pinRadius,
    },
  },
  {
    id: 'kapwa-numbers',
    type: 'symbol',
    source: 'kapwa-pins',
    layout: {
      'text-field': ['get', 'label'],
      'text-font': pinFont,
      'text-size': 12,
      'text-padding': 3,
      'symbol-sort-key': ['get', 'order'],
    },
    paint: { 'text-color': exactPinPaint.edge },
  },
];

/** All but the mark, which would take the clicks on a pin under it. */
const clickableLayers = ['kapwa-pin-edges', 'kapwa-pins', 'kapwa-numbers'];

/**
 * A person's facts on a map, at the places with coordinates they took place at or in, the dated ones numbered in order. The
 * same stops are a list beside the map, which reads out and takes the keyboard. The address holds the chosen stop by its
 * fact, which the list and the map both show.
 */
@Component({
  imports: [HlmBadge, HlmButton, HlmItemImports, LoadFailed, MapCanvas, MapsOffNotice, MissingRecord, NgTemplateOutlet, PageNotice, RouterLink],
  providers: [provideIcons({ lucideMapPinOff })],
  host: { class: 'block' },
  template: `
    @if (!site.maps().enabled) {
      <div class="p-4 md:p-6">
        <app-maps-off-notice>
          <a hlmBtn variant="outline" size="sm" [routerLink]="['/persons', personId()]">Go to the person's page</a>
        </app-maps-off-notice>
      </div>
    } @else if (state().status === 'missing') {
      <div class="p-4 md:p-6"><app-missing-record kind="persons" /></div>
    } @else if (state().status === 'failed') {
      <div class="p-4 md:p-6"><app-load-failed (again)="again.next()" /></div>
    } @else if (person(); as person) {
      @if (rows().length === 0) {
        <div class="p-4 md:p-6">
          @if (person.masked) {
            <app-page-notice icon="lucideMapPinOff" heading="No map of this person" text="The facts of this person are not shown to you.">
              <a hlmBtn variant="outline" size="sm" [routerLink]="['/persons', person.id]">Go to the person's page</a>
            </app-page-notice>
          } @else {
            <app-page-notice icon="lucideMapPinOff" heading="Nothing to put on a map" [text]="nothingToDraw(name(), person.unmappedFactCount)">
              <a hlmBtn variant="outline" size="sm" [routerLink]="['/persons', person.id]">Go to the person's page</a>
            </app-page-notice>
          }
        </div>
      } @else {
        <!-- Fills the window under the app's header, whose trail names the person and links to their page. On a phone the list is below the map. -->
        <div class="flex h-[calc(100svh-3.5rem)] min-h-120 flex-col md:flex-row">
          <h1 class="sr-only">Map of {{ name() }}</h1>
          <div class="min-h-0 min-w-0 flex-1">
            <app-map-canvas
              [label]="'Map of ' + name()"
              [camera]="camera()"
              [sources]="sources()"
              [layers]="layers"
              [clickableLayers]="clickableLayers"
              [popup]="popup"
              (featureClicked)="chooseAt($event)"
              (featureHovered)="hoveredKey.set(keyOf($event))"
              (clicked)="choose(null)"
            />
          </div>

          <section aria-labelledby="stops-heading" class="min-h-0 flex-1 overflow-y-auto border-t md:w-80 md:flex-none md:border-t-0 md:border-s">
            <header class="flex flex-wrap items-center justify-between gap-2 px-4 pt-3 pb-2">
              <h2 id="stops-heading" class="text-sm font-semibold">{{ countText(rows().length, 'stop') }} on the map</h2>
              @if (person.unmappedFactCount > 0) {
                <span hlmBadge variant="outline">{{ countText(person.unmappedFactCount, 'fact') }} not on the map</span>
              }
            </header>
            @if (dated().length > 0) {
              <ul class="dated border-t p-2">
                @for (row of dated(); track row.stop.factId) {
                  <ng-container *ngTemplateOutlet="stopRow; context: { $implicit: row }" />
                }
              </ul>
            }
            @if (undated().length > 0) {
              <div class="undated border-t p-2">
                <h3 class="text-muted-foreground px-2.5 py-1 text-xs font-medium">Undated</h3>
                <ul>
                  @for (row of undated(); track row.stop.factId) {
                    <ng-container *ngTemplateOutlet="stopRow; context: { $implicit: row }" />
                  }
                </ul>
              </div>
            }
            @if (drawsHollow()) {
              <p class="text-muted-foreground border-t px-4 py-2 text-xs">
                A hollow pin is approximate: the place itself has no coordinates, so it is drawn at the nearest place around it that does.
              </p>
            }
          </section>
        </div>
      }
    }

    <ng-template #stopRow let-row>
      <li [attr.data-stop]="row.stop.factId">
        <button
          hlmItem
          size="xs"
          type="button"
          class="hover:bg-muted data-hovered:bg-muted aria-pressed:bg-muted cursor-pointer flex-nowrap items-start text-start"
          [attr.aria-pressed]="row === chosen()"
          [attr.data-hovered]="pinKey(row.stop) === hoveredKey() ? '' : null"
          (click)="show(row)"
          (mouseenter)="hoveredKey.set(pinKey(row.stop))"
          (mouseleave)="hoveredKey.set(null)"
        >
          @if (row.number !== null) {
            <span hlmBadge variant="secondary" class="min-w-6 tabular-nums">{{ row.number }}</span>{{ ' ' }}
          }
          <span hlmItemContent class="gap-0">
            <span hlmItemTitle>{{ stopTitle(row.stop) }}</span>{{ ' ' }}
            @if (row.stop.isAlternative) {
              <span hlmBadge variant="outline">Alternative</span>{{ ' ' }}
            }
            @if (stopDate(row.stop); as date) {
              <span class="text-xs">{{ date }}</span>{{ ' ' }}
            }
            @if (row.stop.isApproximate) {
              <span hlmBadge variant="outline">Approximate</span>{{ ' ' }}
            }
            <span class="text-xs">{{ row.stop.untrusted.placeName }}</span>{{ ' ' }}
            @if (row.stop.untrusted.parentPath; as path) {
              <span class="text-muted-foreground text-xs">{{ path }}</span>{{ ' ' }}
            }
            @if (row.stop.isApproximate) {
              <span class="text-muted-foreground text-xs">Drawn at {{ row.stop.untrusted.mappedPlaceName }}</span>
            }
          </span>
        </button>
        @if (row === chosen()) {
          <p class="links flex gap-3 px-2.5 pt-1 pb-2 text-xs" [class.ps-10.5]="row.number !== null">
            <a class="no-underline hover:underline" [routerLink]="['/persons', personId()]" [fragment]="'fact-' + row.stop.factId">Go to the fact</a>
            <a class="no-underline hover:underline" [routerLink]="['/places', row.stop.placeId]">Go to the place</a>
          </p>
        }
        @for (other of row.alternatives; track other.factId) {
          <p class="alternatives text-muted-foreground px-2.5 pb-1 text-xs" [class.ps-10.5]="row.number !== null">
            Or {{ alternativeText(other) }}
          </p>
        }
      </li>
    </ng-template>
  `,
})
export class PersonMapPage {
  protected readonly site = inject(Site);
  private readonly api = inject(ApiService);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  private readonly query = toSignal(this.route.queryParamMap, { requireSync: true });
  private readonly params = toSignal(this.route.paramMap, { requireSync: true });
  protected readonly personId = computed(() => this.params().get('personId')!);
  /** Fires when the user asks after a failed load. */
  protected readonly again = new Subject<void>();

  // Read while maps are off too, for the name that the header's trail shows.
  protected readonly state = loadMergeableByRoute(
    'personId',
    (id) => this.api.personMap(id),
    (keptId) => void this.router.navigate(['/persons', keptId, 'map'], { replaceUrl: true, queryParamsHandling: 'preserve' }),
    this.again,
  );
  protected readonly person = readyValue(this.state);
  protected readonly name = computed(() => {
    const person = this.person();
    return person ? relatedName(person) : '';
  });

  protected readonly layers = layers;
  protected readonly clickableLayers = clickableLayers;
  protected readonly countText = countText;
  protected readonly nothingToDraw = nothingToDraw;
  protected readonly pinKey = pinKey;
  protected readonly stopTitle = stopTitle;
  protected readonly stopDate = stopDate;
  protected readonly alternativeText = alternativeText;

  protected readonly rows = computed(() => stopRows(this.person()?.stops ?? []));
  protected readonly dated = computed(() => this.rows().filter((row) => row.number !== null));
  protected readonly undated = computed(() => this.rows().filter((row) => row.number === null));
  private readonly pins = computed(() => stopPins(this.rows()));
  protected readonly drawsHollow = computed(() => this.pins().some((pin) => !isExact(pin)));

  /** The row of the stop in the address, also when that is an alternative under it. */
  protected readonly chosen = computed(() => {
    const factId = this.query().get('stop');
    return this.rows().find(({ stop, alternatives }) => [stop, ...alternatives].some((s) => s.factId === factId)) ?? null;
  });
  /** The pin under the pointer, or of the stop under it in the list. */
  protected readonly hoveredKey = signal<string | null>(null);

  private readonly pinsDrawn = computed(() => pinSource(this.pins().map(mapPinOf)));
  protected readonly sources = computed<MapSources>(() => {
    const chosen = this.chosen();
    const keys = [chosen && pinKey(chosen.stop), this.hoveredKey()];
    return { 'kapwa-pins': this.pinsDrawn(), 'kapwa-marked': pinSource(this.pins().filter((pin) => keys.includes(pin.key)).map(mapPinOf)) };
  });

  /** Where the map was last sent: at first to the stop in the address, else to every pin. */
  protected readonly camera = linkedSignal<MapCamera>(() => {
    const pins = this.pins();
    const chosen = untracked(this.chosen);
    if (chosen) {
      return cameraOn(chosen);
    }
    return pins.length === 1 ? cameraOn(pins[0].rows[0]) : { fit: pins.map((pin) => pin.point) };
  });

  constructor() {
    namePageWhenLoaded(this.state, 'personId', relatedName);
    const host = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;
    // A stop chosen on the map or in the address may be out of sight in the list, and so may the links that open under it.
    afterRenderEffect(() => {
      const factId = this.chosen()?.stop.factId;
      if (factId) {
        const row = host.querySelector(`[data-stop="${CSS.escape(factId)}"]`);
        // The button last, so that it is what shows where there is no room for both.
        [row?.querySelector('.links'), row?.querySelector('button')].forEach((part) => part?.scrollIntoView?.({ block: 'nearest' }));
      }
    });
  }

  protected readonly popup = (feature: MapFeature): MapPopupContent | null => {
    const here = this.rowsAt(feature);
    if (here.length === 0) {
      return null;
    }
    if (here.length > 1) {
      return {
        title: `${countText(here.length, 'stop')} here`,
        choices: here.map((row) => ({ label: numberedTitle(row), detail: stopDetails(row), pick: () => this.choose(row) })),
      };
    }
    const date = stopDate(here[0].stop);
    return { title: numberedTitle(here[0]), lines: [...(date ? [date] : []), stopPlace(here[0].stop)] };
  };

  protected choose(row: StopRow | null): void {
    void this.router.navigate([], { relativeTo: this.route, queryParams: { stop: row?.stop.factId ?? null }, queryParamsHandling: 'merge', replaceUrl: true });
  }

  /** Chooses the stop and moves the map to it. */
  protected show(row: StopRow): void {
    this.choose(row);
    this.camera.set(cameraOn(row));
  }

  /** Chooses the stop of the pin clicked. Of several, the popup asks which, and one of them chosen before stays. */
  protected chooseAt(feature: MapFeature): void {
    this.choose(chosenAt(this.rowsAt(feature), this.chosen()));
  }

  protected keyOf(feature: MapFeature | null): string | null {
    return feature ? String(feature.properties['pin']) : null;
  }

  private rowsAt(feature: MapFeature): StopRow[] {
    return this.pins().find((pin) => pin.key === this.keyOf(feature))?.rows ?? [];
  }
}

/** Hollow only when every stop at the pin is approximate. */
function isExact(pin: StopPin): boolean {
  return pin.rows.some((row) => !row.stop.isApproximate);
}

function mapPinOf(pin: StopPin): MapPin {
  return {
    point: pin.point,
    properties: {
      pin: pin.key,
      label: pinLabel(pin.rows),
      exact: isExact(pin),
      // Undated stops alone come after any number.
      order: pin.rows[0].number ?? Number.MAX_SAFE_INTEGER,
    },
  };
}

/** The stop from as far off as suits the place it is drawn at. */
function cameraOn({ stop }: StopRow): MapCamera {
  return { center: stop, zoom: zoomForDepth(stop.mappedPlaceDepth) };
}
