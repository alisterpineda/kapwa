import { Component, computed, inject } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { HlmDialogService } from '@spartan-ng/helm/dialog';
import { HlmDropdownMenuImports } from '@spartan-ng/helm/dropdown-menu';
import { HlmSeparator } from '@spartan-ng/helm/separator';
import { HlmSkeleton } from '@spartan-ng/helm/skeleton';
import { Subject } from 'rxjs';
import { ApiService } from '../core/api.service';
import { PlaceChildView, PlacePageView } from '../core/models';
import { EditService } from '../core/edit.service';
import { SessionService } from '../core/session.service';
import { Site } from '../core/site';
import { Toasts } from '../core/toasts';
import { HeaderActions } from '../core/header-actions';
import { KeptRecords, rememberOpened } from '../core/kept-records';
import { LoadFailed } from '../core/load-failed';
import { MissingRecord } from '../core/missing-record';
import { RailNotes } from '../core/rail-notes';
import { loadMergeableByRoute, namePageWhenLoaded, readyValue } from '../core/route-load';
import { Confirmations } from '../edit/confirm-dialog';
import { confirmThen, openEditDialog } from '../edit/open-dialog';
import { RecordActions } from '../edit/record-actions';
import { PlaceMiniMap } from '../maps/place-mini-map';
import { coordinatesText, pointOf } from './coordinates';
import { MergePlaceDialog } from './merge-place-dialog';
import { PlaceDialog } from './place-dialog';
import { PlaceFacts, PlaceScope } from './place-facts';
import { childCountsText, placeCountsText } from './place-lines';
import { IssueNotice } from '../issues/issue-notice';

/** One place: where it sits, the facts recorded there, and the places under it. */
@Component({
  imports: [
    IssueNotice,
    LoadFailed,
    MissingRecord,
    RouterLink,
    HlmDropdownMenuImports,
    HlmSeparator,
    HlmSkeleton,
    HeaderActions,
    PlaceFacts,
    PlaceMiniMap,
    RailNotes,
    RecordActions,
  ],
  template: `
    @switch (state().status) {
      @case ('missing') {
        <app-missing-record kind="places" />
      }
      @case ('failed') {
        <app-load-failed (again)="again.next()" />
      }
      @case ('ready') {
        @if (ready(); as place) {
          <header class="mb-6 flex flex-wrap items-start justify-between gap-x-6 gap-y-4 border-b border-border pb-5">
            <div class="min-w-0 space-y-1">
              <h1 class="text-2xl font-semibold tracking-tight leading-tight">{{ place.untrusted.name }}</h1>
              @if (place.ancestors.length > 0) {
                <p class="ancestors text-sm text-muted-foreground">
                  In
                  @for (above of place.ancestors; track above.id; let last = $last) {<a class="text-foreground no-underline hover:underline" [routerLink]="['/places', above.id]">{{ above.untrusted.name }}</a>{{ last ? '' : ', ' }}}
                </p>
              }
              @if (place.untrusted.alternativeNames.length > 0) {
                <p class="also-written text-xs text-muted-foreground">
                  Also written: <span class="text-foreground">{{ place.untrusted.alternativeNames.join(', ') }}</span>
                </p>
              }
              @if (coordinates(place); as text) {
                <p class="coordinates text-xs text-muted-foreground">{{ text }}</p>
              }
              <p class="counts text-xs text-muted-foreground">{{ counts() }}</p>
            </div>
            <app-header-actions type="place" [recordId]="place.id" [name]="place.untrusted.name">
              @if (session.canEdit()) {
                <app-record-actions
                  [moreLabel]="'More actions for ' + place.untrusted.name"
                  [menu]="placeMenu"
                  [menuData]="{ $implicit: place }"
                  (edited)="edit(place)"
                />
              }
            </app-header-actions>
          </header>
          <app-issue-notice type="place" [recordId]="place.id" class="mb-6 block" />

          <div class="grid gap-8 lg:grid-cols-[minmax(0,1fr)_19rem]">
            <app-place-facts [place]="place" [scope]="scope()" [offersScope]="offersScope()" />

            <aside class="rail min-w-0 border-t border-border pt-6 lg:border-t-0 lg:border-l lg:pt-0 lg:pl-6">
              @if (showsMap()) {
                <!-- Loaded apart from the page, with the map code. The box before it is as tall, so nothing moves when it comes. -->
                @defer {
                  <app-place-mini-map [place]="place" />
                } @placeholder {
                  <div hlmSkeleton class="h-64"></div>
                } @error {
                  <p class="text-xs text-muted-foreground">Could not load the map.</p>
                }
                <hlm-separator class="my-5" />
              }
              <section class="space-y-3" aria-labelledby="places-within-heading">
                <header class="flex items-center justify-between gap-2">
                  <h2 id="places-within-heading" class="text-sm font-semibold">Places within</h2>
                  @if (place.children.length > 0) {
                    <span class="text-xs tabular-nums text-muted-foreground">{{ place.children.length }}</span>
                  }
                </header>
                @if (place.children.length > 0) {
                  <p class="text-xs text-muted-foreground">Counts include the places inside each.</p>
                }
                @if (place.children.length === 0) {
                  <p class="text-xs text-muted-foreground">No places inside {{ place.untrusted.name }}.</p>
                } @else {
                  <ul class="children divide-y divide-border/70">
                    @for (child of place.children; track child.id) {
                      <li class="flex items-baseline justify-between gap-3 py-2 first:pt-0">
                        <a class="min-w-0 truncate text-sm font-medium no-underline hover:underline" [routerLink]="['/places', child.id]">{{ child.untrusted.name }}</a>
                        <span class="shrink-0 text-xs tabular-nums text-muted-foreground">{{ childCounts(child) }}</span>
                      </li>
                    }
                  </ul>
                }
              </section>

              @if (place.untrusted.notes; as notes) {
                <hlm-separator class="my-5" />

                <section appRailNotes class="place-notes" headingId="place-notes-heading" [notes]="notes"></section>
              }
            </aside>
          </div>
        }
      }
    }

    <ng-template #placeMenu let-place>
      <hlm-dropdown-menu class="min-w-52">
        <button hlmDropdownMenuItem type="button" (triggered)="merge(place)">Merge into another place…</button>
        <hlm-dropdown-menu-separator />
        @if (inUse(place)) {
          <button hlmDropdownMenuItem type="button" variant="destructive" disabled class="flex-col items-start gap-0.5">
            <span>Delete place</span>
            <span class="in-use text-xs font-normal text-muted-foreground">Move or remove its facts and the places in it first.</span>
          </button>
        } @else {
          <button hlmDropdownMenuItem type="button" variant="destructive" (triggered)="remove(place)">Delete place</button>
        }
      </hlm-dropdown-menu>
    </ng-template>
  `,
})
export class PlacePage {
  protected readonly session = inject(SessionService);
  private readonly site = inject(Site);
  private readonly api = inject(ApiService);
  private readonly edits = inject(EditService);
  private readonly kept = inject(KeptRecords);
  private readonly dialogs = inject(HlmDialogService);
  private readonly confirmations = inject(Confirmations);
  private readonly toasts = inject(Toasts);
  private readonly router = inject(Router);
  /** Fires when a write has succeeded, or the user asks after a failed load, so the page loads again. */
  protected readonly again = new Subject<void>();

  protected readonly state = loadMergeableByRoute(
    'placeId',
    (id) => this.api.place(id),
    (keptId) => void this.router.navigate(['/places', keptId], { replaceUrl: true }),
    this.again,
  );
  protected readonly ready = readyValue(this.state);

  private readonly address = toSignal(inject(ActivatedRoute).queryParamMap, { requireSync: true });

  /** Whether a place inside this one has a fact, so the page offers a choice of which facts to show. */
  protected readonly offersScope = computed(() => {
    const place = this.ready();
    return !!place && place.withPlacesWithin.factCount > place.factCount;
  });

  /** The address's choice, or without one the facts here, unless all the facts are in places inside this one. */
  protected readonly scope = computed<PlaceScope>(() => {
    if (!this.offersScope()) {
      return 'here';
    }
    const asked = this.address().get('scope');
    if (asked === 'here' || asked === 'within') {
      return asked;
    }
    return this.ready()!.factCount === 0 ? 'within' : 'here';
  });

  protected readonly counts = computed(() => {
    const place = this.ready();
    if (!place) {
      return '';
    }
    const { factCount, personCount, citationCount } = this.scope() === 'within' ? place.withPlacesWithin : place;
    return placeCountsText(factCount, personCount ?? 0, citationCount ?? 0, place.children.length);
  });

  protected readonly coordinates = coordinatesText;

  /** Whether maps are on and there is a pin to show: the place's own, or that of a place directly in it. */
  protected readonly showsMap = computed(() => {
    const place = this.ready();
    return !!place && this.site.maps().enabled && [place, ...place.children].some((on) => pointOf(on) !== null);
  });

  protected childCounts(child: PlaceChildView): string {
    return childCountsText(child.factCount ?? 0, child.personCount ?? 0);
  }

  constructor() {
    namePageWhenLoaded(this.state, 'placeId', (place) => place.untrusted.name);
    rememberOpened('place', computed(() => this.ready()?.id ?? null));
  }

  protected inUse(place: PlacePageView): boolean {
    return place.factCount > 0 || place.children.length > 0;
  }

  /** Asks, then deletes the place and opens the list; a refusal shows in a toast. */
  protected remove(place: PlacePageView): void {
    confirmThen(
      this.confirmations,
      { title: 'Delete place', text: `Delete ${place.untrusted.name}? No facts or places are in it.`, confirmLabel: 'Delete' },
      () => this.edits.deletePlace(place.id),
      () => void this.router.navigateByUrl('/places'),
      (message) => this.toasts.error('Could not delete the place', message),
    );
  }

  protected merge(place: PlacePageView): void {
    openEditDialog<string>(
      this.dialogs,
      MergePlaceDialog,
      {
        placeId: place.id,
        name: place.untrusted.name,
        alternativeNames: place.untrusted.alternativeNames,
        factCount: place.factCount,
        childCount: place.children.length,
        latitude: place.latitude,
        longitude: place.longitude,
      },
      (keptId) => {
        this.kept.rereadPins();
        void this.router.navigate(['/places', keptId]);
      },
    );
  }

  protected edit(place: PlacePageView): void {
    const parent = place.ancestors[0];
    openEditDialog(
      this.dialogs,
      PlaceDialog,
      {
        place: {
          id: place.id,
          name: place.untrusted.name,
          alternativeNames: place.untrusted.alternativeNames,
          notes: place.untrusted.notes,
          latitude: place.latitude,
          longitude: place.longitude,
          parent: parent ? { id: parent.id, name: parent.untrusted.name } : null,
        },
      },
      () => this.again.next(),
    );
  }
}
