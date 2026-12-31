import { Component, computed, effect, inject, linkedSignal, signal, untracked } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Params, Router, RouterLink } from '@angular/router';
import { provideIcons } from '@ng-icons/core';
import { lucideSearchX } from '@ng-icons/lucide';
import { HlmBadge } from '@spartan-ng/helm/badge';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmFieldImports } from '@spartan-ng/helm/field';
import { HlmInput } from '@spartan-ng/helm/input';
import { HlmItemImports } from '@spartan-ng/helm/item';
import { HlmSwitch } from '@spartan-ng/helm/switch';
import { EMPTY } from 'rxjs';
import { ApiService } from '../core/api.service';
import { countText } from '../core/counts';
import { FacetFilter, FacetOption } from '../core/facet-filter';
import { label } from '../core/labels';
import { ResetFilters } from '../core/list-chrome';
import { ListFailed } from '../core/list-failed';
import { createListLoader } from '../core/list-loader';
import { parseFilterYear } from '../core/list-query';
import { PlaceMapPin } from '../core/models';
import { PageNotice } from '../core/page-notice';
import { Site } from '../core/site';
import { factTypes } from '../core/vocabulary';
import { MapCamera, MapCanvas, MapFeature, MapLayer, MapPopupContent, MapSources } from '../maps/map-canvas';
import { MapPin, chosenAt, exactPinPaint, pinFont, pinPaint, pinSource, zoomForDepth } from '../maps/map-pins';
import { MapsOffNotice } from '../maps/maps-off-notice';
import { PlacesView } from './places-view';

type YearEnd = 'yearFrom' | 'yearTo';

/** What the map is narrowed to, by the names the address and the server know them by. Left out, a filter keeps everything. */
type MapFilters = Partial<Record<'type' | YearEnd | 'includeRolledUp', string>>;

const noFilters: Record<keyof MapFilters, null> = { type: null, yearFrom: null, yearTo: null, includeRolledUp: null };

/**
 * From the bottom up: the clusters, with what their places come to, the mark around the chosen place's pin, which shows also
 * when the pin is in a cluster, and the pins, hollow for a place with no fact of its own.
 */
const layers: readonly MapLayer[] = [
  {
    id: 'kapwa-clusters',
    type: 'circle',
    source: 'kapwa-places',
    filter: ['has', 'point_count'],
    paint: { ...pinPaint, 'circle-radius': ['step', ['get', 'factTotal'], 30, 1000, 38] },
  },
  {
    id: 'kapwa-cluster-totals',
    type: 'symbol',
    source: 'kapwa-places',
    filter: ['has', 'point_count'],
    layout: {
      'text-field': ['concat', ['get', 'factTotal'], ' facts\n', ['get', 'placeTotal'], ' places'],
      'text-font': pinFont,
      'text-size': 11,
      'text-allow-overlap': true,
    },
    paint: { 'text-color': '#ffffff' },
  },
  {
    id: 'kapwa-chosen',
    type: 'circle',
    source: 'kapwa-chosen',
    paint: { 'circle-color': pinPaint['circle-color'], 'circle-opacity': 0.3, 'circle-radius': 18 },
  },
  {
    id: 'kapwa-pins',
    type: 'circle',
    source: 'kapwa-places',
    filter: ['!', ['has', 'point_count']],
    paint: {
      'circle-color': exactPinPaint.fill,
      'circle-stroke-color': exactPinPaint.edge,
      'circle-stroke-width': ['case', ['get', 'exact'], 2, 3],
      'circle-radius': ['case', ['get', 'exact'], 8, 6],
    },
  },
];

/** All but the mark, which would take the clicks on a cluster under it. */
const clickableLayers = layers.map((layer) => layer.id).filter((id) => id !== 'kapwa-chosen');

/**
 * Every place of the tree with coordinates on a map, counting the facts at it and, unless told not to, those at places
 * inside it that have none. Beside the map the same places are a list, which reads out and takes the keyboard. The
 * address holds the filters and the chosen place, which the list, the map and the box over the list all show.
 */
@Component({
  imports: [
    FacetFilter,
    HlmBadge,
    HlmButton,
    HlmFieldImports,
    HlmInput,
    HlmItemImports,
    HlmSwitch,
    ListFailed,
    MapCanvas,
    MapsOffNotice,
    PageNotice,
    PlacesView,
    ResetFilters,
    RouterLink,
  ],
  providers: [provideIcons({ lucideSearchX })],
  host: { class: 'block' },
  template: `
    @if (!site.maps().enabled) {
      <div class="p-4 md:p-6">
        <app-maps-off-notice>
          <a hlmBtn variant="outline" size="sm" routerLink="/places">Go to the list of places</a>
        </app-maps-off-notice>
      </div>
    } @else {
      <!-- Fills the window under the app's header. On a phone the list is below the map. -->
      <div class="flex h-[calc(100svh-3.5rem)] min-h-120 flex-col">
        <header class="flex flex-wrap items-center gap-x-4 gap-y-2 border-b px-4 py-2">
          <h1 class="text-lg font-semibold">Places map</h1>
          <app-places-view class="max-md:ms-auto" view="map" />
          <div role="toolbar" aria-label="Filter the map" class="flex flex-wrap items-center gap-x-4 gap-y-2">
            <app-facet-filter label="Fact type" [options]="typeOptions()" [picked]="types()" (pickedChange)="setTypes($event)" />
            <div role="group" aria-label="Years" class="flex items-center gap-1.5 text-sm">
              <span aria-hidden="true">Years</span>
              @for (end of yearEnds; track end.key) {
                <input
                  hlmInput
                  class="h-7 w-16"
                  inputmode="numeric"
                  [placeholder]="end.word"
                  [attr.aria-label]="end.word + ' year'"
                  [attr.aria-invalid]="yearError() ? true : null"
                  [attr.aria-describedby]="yearError() ? 'years-error' : null"
                  [value]="typedYears()[end.key]"
                  (change)="setYear(end.key, $any($event.target).value)"
                />
              }
            </div>
            <div class="flex items-center gap-2">
              <hlm-switch inputId="include-rolled-up" size="sm" [checked]="includesRolledUp()" (checkedChange)="setFilters({ includeRolledUp: $event ? null : 'false' })" />
              <label hlmFieldLabel class="cursor-pointer font-normal" for="include-rolled-up">Include rolled-up places</label>
            </div>
            <app-reset-filters [shown]="narrowed()" (reset)="reset()" />
          </div>
          @if (yearError(); as error) {
            <p id="years-error" role="alert" class="text-destructive basis-full text-sm">{{ error }}</p>
          }
        </header>

        <div class="flex min-h-0 flex-1 flex-col md:flex-row">
          <div class="min-h-0 min-w-0 flex-1">
            <app-map-canvas
              label="Map of the places"
              [camera]="camera()"
              [sources]="sources()"
              [layers]="layers"
              [clickableLayers]="clickableLayers"
              [popup]="popup"
              (featureClicked)="chooseAt($event)"
              (clicked)="choose(null)"
            />
          </div>

          <section aria-labelledby="plotted-heading" class="flex min-h-0 flex-1 flex-col border-t max-md:overflow-y-auto md:w-80 md:flex-none md:border-t-0 md:border-s">
            @let state = loaded();
            @if (state?.failed) {
              <h2 id="plotted-heading" class="sr-only">Places on the map</h2>
              <app-list-failed class="p-4" what="the places" (again)="list.reload()" />
            } @else if (state?.result; as map) {
              <header class="flex flex-wrap items-center justify-between gap-2 px-4 pt-3 pb-2">
                <h2 id="plotted-heading" class="text-sm font-semibold">{{ countText(map.pins.length, 'place') }} on the map</h2>
                @if (map.unmappedPlaceCount > 0) {
                  <a hlmBadge variant="outline" class="no-underline" routerLink="/places" [queryParams]="{ coordinates: 'none' }">{{ countText(map.unmappedPlaceCount, 'place') }} not on the map</a>
                }
              </header>

              @if (chosenId(); as id) {
                <div class="chosen bg-background top-0 px-4 pb-3 max-md:sticky" aria-live="polite">
                  <div hlmItem variant="muted" size="sm">
                    <div hlmItemContent>
                      @if (chosen(); as pin) {
                        <a hlmItemTitle class="no-underline hover:underline" [routerLink]="['/places', id]">{{ pin.untrusted.name }}</a>
                        @if (pin.untrusted.parentPath; as path) {
                          <p class="text-muted-foreground text-xs">{{ path }}</p>
                        }
                        <p class="text-xs">{{ countsOf(pin) }}</p>
                        @if (pin.rolledUpPlaces.length > 0) {
                          <p class="text-muted-foreground text-xs">
                            With no coordinates:
                            @for (within of pin.rolledUpPlaces; track within.id; let last = $last) {<a class="text-foreground no-underline hover:underline" [routerLink]="['/places', within.id]">{{ within.untrusted.name }}</a>{{ last ? '' : ', ' }}}
                            @if (pin.rolledUpPlaceCount > pin.rolledUpPlaces.length) {
                              and {{ pin.rolledUpPlaceCount - pin.rolledUpPlaces.length }} more
                            }
                          </p>
                        }
                      } @else {
                        <p class="text-sm"><a class="font-medium no-underline hover:underline" [routerLink]="['/places', id]">The place you chose</a> has no pin: it has no coordinates, or no fact that the filters keep.</p>
                      }
                    </div>
                  </div>
                </div>
              }

              @if (map.pins.length === 0) {
                <div class="px-4 pb-4">
                  @if (narrowed()) {
                    <app-page-notice icon="lucideSearchX" heading="No places match" text="Try fewer filters." [inPage]="true">
                      <button hlmBtn variant="outline" size="sm" type="button" (click)="reset()">Clear filters</button>
                    </app-page-notice>
                  } @else {
                    <p class="text-muted-foreground text-sm">No place with a fact has coordinates yet.</p>
                  }
                </div>
              } @else {
                <ul class="plotted border-t p-2 md:min-h-0 md:flex-1 md:overflow-y-auto">
                  @for (pin of map.pins; track pin.placeId) {
                    <li>
                      <button hlmItem size="xs" type="button" class="hover:bg-muted aria-pressed:bg-muted cursor-pointer text-start" [attr.aria-pressed]="pin.placeId === chosenId()" (click)="show(pin)">
                        <span hlmItemContent class="gap-0">
                          <span hlmItemTitle>{{ pin.untrusted.name }}</span>{{ ' ' }}
                          @if (pin.untrusted.parentPath; as path) {
                            <span class="text-muted-foreground text-xs">{{ path }}</span>{{ ' ' }}
                          }
                          <span class="text-muted-foreground text-xs">{{ countsOf(pin) }}</span>
                        </span>
                      </button>
                    </li>
                  }
                </ul>
                @if (drawsHollow()) {
                  <p class="text-muted-foreground border-t px-4 py-2 text-xs">
                    A hollow pin is a place with no fact of its own, only facts at places inside it that have no coordinates.
                  </p>
                }
              }
            }
          </section>
        </div>
      </div>
    }
  `,
})
export class PlacesMapPage {
  protected readonly site = inject(Site);
  private readonly api = inject(ApiService);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  private readonly query = toSignal(this.route.queryParamMap, { requireSync: true });

  protected readonly layers = layers;
  protected readonly clickableLayers = clickableLayers;
  protected readonly countText = countText;
  protected readonly countsOf = countsOf;
  protected readonly yearEnds: readonly { key: YearEnd; word: string }[] = [
    { key: 'yearFrom', word: 'From' },
    { key: 'yearTo', word: 'To' },
  ];

  /** The filters in the address, without what they do not take, such as a first year after the last. */
  private readonly filters = computed<MapFilters>(() => {
    const query = this.query();
    const types = (query.get('type') ?? '').split(',');
    const type = factTypes.filter((t) => types.includes(t)).join(',');
    const years = readYears({ yearFrom: query.get('yearFrom') ?? '', yearTo: query.get('yearTo') ?? '' });
    return {
      ...(type && { type }),
      ...('error' in years ? {} : years),
      ...(query.get('includeRolledUp') === 'false' && { includeRolledUp: 'false' }),
    };
  });
  protected readonly types = computed(() => this.filters().type?.split(',') ?? []);
  protected readonly includesRolledUp = computed(() => this.filters().includeRolledUp === undefined);
  protected readonly narrowed = computed(() => Object.keys(this.filters()).length > 0);

  private readonly years = computed<Record<YearEnd, string>>(
    () => {
      const { yearFrom = '', yearTo = '' } = this.filters();
      return { yearFrom, yearTo };
    },
    { equal: (a, b) => a.yearFrom === b.yearFrom && a.yearTo === b.yearTo },
  );
  /** The years as typed, which reach the address only once both can be read, and until then stay when the rest of it changes. */
  protected readonly typedYears = linkedSignal(() => this.years());
  protected readonly yearError = computed(() => {
    const years = readYears(this.typedYears());
    return 'error' in years ? years.error : null;
  });

  protected readonly list = createListLoader({
    params: this.filters,
    load: (params) => (this.site.maps().enabled ? this.api.placesMap(params) : EMPTY),
  });
  protected readonly loaded = this.list.loaded;
  private readonly pins = computed<readonly PlaceMapPin[]>(() => this.loaded()?.result?.pins ?? []);
  protected readonly drawsHollow = computed(() => this.pins().some((pin) => pin.directFactCount === 0));

  /** The types to filter by: those of any fact at a place, and those picked, which an old address may have of no fact. */
  protected readonly typeOptions = computed<FacetOption[]>(() => {
    const offered = [...(this.loaded()?.result?.availableFactTypes ?? []), ...this.types()];
    return factTypes.filter((t) => offered.includes(t)).map((value) => ({ value, label: label(value), count: null }));
  });

  protected readonly chosenId = computed(() => this.query().get('place'));
  protected readonly chosen = computed(() => this.pins().find((pin) => pin.placeId === this.chosenId()) ?? null);

  private readonly placeSource = computed<MapSources[`kapwa-${string}`]>(() => ({
    ...pinSource(this.pins().map(mapPinOf)),
    cluster: true,
    clusterRadius: 60,
    clusterMaxZoom: 11,
    clusterProperties: { factTotal: ['+', ['get', 'totalFacts']], placeTotal: ['+', ['get', 'totalPlaces']] },
  }));
  protected readonly sources = computed<MapSources>(() => {
    const chosen = this.chosen();
    return { 'kapwa-places': this.placeSource(), 'kapwa-chosen': pinSource(chosen ? [mapPinOf(chosen)] : []) };
  });

  /** Where the map was last sent. From there it stays where the user moves it, whatever the filters do. */
  protected readonly camera = signal<MapCamera>({ fit: [] });

  constructor() {
    // Looks at the place in the address, else at every pin, once there are any.
    const placed = effect(() => {
      const pins = this.pins();
      if (pins.length === 0) {
        return;
      }
      untracked(() => {
        const chosen = this.chosen();
        this.camera.set(chosen ? cameraOn(chosen) : { fit: pins });
      });
      placed.destroy();
    });
  }

  protected readonly popup = (feature: MapFeature): MapPopupContent | null => {
    const here = this.pinsAt(feature);
    if (here.length === 0) {
      return null;
    }
    return here.length === 1
      ? { title: here[0].untrusted.name, lines: [countsOf(here[0])] }
      : {
          title: `${countText(here.length, 'place')} here`,
          choices: here.map((p) => ({ label: p.untrusted.name, detail: countsOf(p), pick: () => this.choose(p.placeId) })),
        };
  };

  protected choose(placeId: string | null): void {
    this.navigate({ place: placeId });
  }

  /** Chooses the place of the pin clicked. Of several one over the other, the popup asks which, and one of them chosen before stays. */
  protected chooseAt(feature: MapFeature): void {
    this.choose(chosenAt(this.pinsAt(feature), this.chosen())?.placeId ?? null);
  }

  /** The pin and those at the same coordinates, of which the map finds only the topmost. None for a pin the filters just left out. */
  private pinsAt(feature: MapFeature): PlaceMapPin[] {
    const pin = this.pins().find((p) => p.placeId === feature.properties['placeId']);
    return this.pins().filter((p) => p.latitude === pin?.latitude && p.longitude === pin.longitude);
  }

  /** Chooses the place and moves the map to it. */
  protected show(pin: PlaceMapPin): void {
    this.choose(pin.placeId);
    this.camera.set(cameraOn(pin));
  }

  protected setTypes(types: string[]): void {
    this.setFilters({ type: types.join(',') || null });
  }

  protected setYear(end: YearEnd, text: string): void {
    this.typedYears.update((years) => ({ ...years, [end]: text }));
    const years = readYears(this.typedYears());
    if (!('error' in years)) {
      this.setFilters({ yearFrom: null, yearTo: null, ...years });
    }
  }

  protected reset(): void {
    // Years that could not be read never reached the address, so clearing that leaves them in their boxes.
    this.typedYears.set({ yearFrom: '', yearTo: '' });
    this.setFilters(noFilters);
  }

  protected setFilters(filters: Partial<Record<keyof MapFilters, string | null>>): void {
    this.navigate(filters);
  }

  private navigate(queryParams: Params): void {
    void this.router.navigate([], { relativeTo: this.route, queryParams, queryParamsHandling: 'merge', replaceUrl: true });
  }
}

/** The years typed, without a blank one, or what is wrong with them. */
function readYears(typed: Record<YearEnd, string>): Partial<Record<YearEnd, string>> | { error: string } {
  const years: Partial<Record<YearEnd, string>> = {};
  for (const end of ['yearFrom', 'yearTo'] as const) {
    if (typed[end].trim() === '') {
      continue;
    }
    const year = parseFilterYear(typed[end]);
    if (year === null) {
      return { error: 'Write each year as a number from 1 to 9999.' };
    }
    years[end] = String(year);
  }
  return Number(years.yearFrom) > Number(years.yearTo) ? { error: 'The first year is after the last.' } : years;
}

function mapPinOf(pin: PlaceMapPin): MapPin {
  const exact = pin.directFactCount > 0;
  return {
    point: pin,
    properties: {
      placeId: pin.placeId,
      exact,
      totalFacts: pin.directFactCount + pin.rolledUpFactCount,
      totalPlaces: Number(exact) + pin.rolledUpPlaceCount,
    },
  };
}

/** The pin from as far off as suits its place. */
function cameraOn(pin: PlaceMapPin): MapCamera {
  return { center: pin, zoom: zoomForDepth(pin.depth) };
}

/** What a pin counts: "2 facts here · 3 in 1 unmapped place within", without a part that has no fact. */
function countsOf(pin: PlaceMapPin): string {
  const within = `in ${countText(pin.rolledUpPlaceCount, 'unmapped place')} within`;
  if (pin.directFactCount === 0) {
    return `${countText(pin.rolledUpFactCount, 'fact')} ${within}`;
  }
  const here = `${countText(pin.directFactCount, 'fact')} here`;
  return pin.rolledUpFactCount === 0 ? here : `${here} · ${pin.rolledUpFactCount} ${within}`;
}
