import { Component, computed, inject, linkedSignal } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideChevronDown, lucideChevronUp, lucideEllipsis, lucidePencil } from '@ng-icons/lucide';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmButtonGroup } from '@spartan-ng/helm/button-group';
import { HlmDialogService } from '@spartan-ng/helm/dialog';
import { HlmDropdownMenuImports } from '@spartan-ng/helm/dropdown-menu';
import { HlmSeparator } from '@spartan-ng/helm/separator';
import { HlmToggleGroupImports } from '@spartan-ng/helm/toggle-group';
import { Subject, tap } from 'rxjs';
import { ApiService } from '../core/api.service';
import { PlaceChildView, PlacePageView } from '../core/models';
import { label } from '../core/labels';
import { EditService } from '../core/edit.service';
import { SessionService } from '../core/session.service';
import { Toasts } from '../core/toasts';
import { LoadFailed } from '../core/load-failed';
import { RailNotes } from '../core/rail-notes';
import { loadByRoute, namePageWhenLoaded, readyValue } from '../core/route-load';
import { Confirmations } from '../edit/confirm-dialog';
import { confirmThen, openEditDialog } from '../edit/open-dialog';
import { CitationChip } from '../persons/citation-chip';
import { relatedName } from '../persons/person-lines';
import { MergePlaceDialog } from './merge-place-dialog';
import { PlaceDialog } from './place-dialog';
import {
  childCountsText,
  dateCellText,
  distinctCitationLinks,
  placeCountsText,
  typeCounts,
  visibleFacts,
  whoOf,
} from './place-lines';
import { IssueNotice } from '../issues/issue-notice';

/** One place: where it sits, the facts recorded there, and the places under it. */
@Component({
  imports: [
    IssueNotice,
    LoadFailed,
    RouterLink,
    NgIcon,
    HlmButton,
    HlmButtonGroup,
    HlmDropdownMenuImports,
    HlmSeparator,
    HlmToggleGroupImports,
    CitationChip,
    RailNotes,
  ],
  providers: [provideIcons({ lucideChevronDown, lucideChevronUp, lucideEllipsis, lucidePencil })],
  template: `
    @switch (state().status) {
      @case ('missing') {
        <p class="text-sm text-muted-foreground">No such place.</p>
      }
      @case ('failed') {
        <app-load-failed />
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
              <p class="counts text-xs text-muted-foreground">{{ counts() }}</p>
            </div>
            @if (session.canEdit()) {
              <div hlmButtonGroup class="shrink-0">
                <button hlmBtn type="button" variant="outline" size="sm" class="gap-1.5" (click)="edit(place)">
                  <ng-icon name="lucidePencil" class="text-xs" aria-hidden="true" />
                  <span>Edit</span>
                </button>
                <button
                  hlmBtn
                  type="button"
                  variant="outline"
                  size="icon-sm"
                  class="row-menu"
                  [attr.aria-label]="'More actions for ' + place.untrusted.name"
                  [hlmDropdownMenuTrigger]="placeMenu"
                  [hlmDropdownMenuTriggerData]="{ $implicit: place }"
                  align="end"
                >
                  <ng-icon name="lucideEllipsis" />
                </button>
              </div>
            }
          </header>
          <app-issue-notice type="place" [recordId]="place.id" class="mb-6 block" />

          <div class="grid gap-8 lg:grid-cols-[minmax(0,1fr)_19rem]">
            <section class="min-w-0 space-y-3" aria-labelledby="facts-here-heading">
              <header class="flex items-center justify-between gap-2">
                <h2 id="facts-here-heading" class="text-sm font-semibold">Facts here</h2>
                @if (facts().length > 1) {
                  <button
                    hlmBtn
                    type="button"
                    variant="ghost"
                    size="xs"
                    class="sort-date text-muted-foreground hover:text-foreground gap-1"
                    [attr.aria-label]="ascending() ? 'Date, oldest first. Switch to newest first' : 'Date, newest first. Switch to oldest first'"
                    (click)="ascending.set(!ascending())"
                  >
                    <span>Date</span>
                    <ng-icon [name]="ascending() ? 'lucideChevronUp' : 'lucideChevronDown'" class="text-xs" aria-hidden="true" />
                  </button>
                }
              </header>

              @if (facts().length === 0) {
                <p class="text-sm text-muted-foreground">No facts are recorded here.</p>
              } @else {
                @if (types().length > 1) {
                  <hlm-toggle-group
                    class="fact-filters flex-wrap"
                    type="single"
                    variant="outline"
                    size="sm"
                    spacing="1"
                    [nullable]="false"
                    [value]="activeType() ?? ''"
                    (valueChange)="setType($any($event))"
                    aria-label="Filter facts by type"
                  >
                    <button hlmToggleGroupItem type="button" value="">
                      <span>All</span>{{ ' ' }}<span class="text-muted-foreground tabular-nums">{{ facts().length }}</span>
                    </button>
                    @for (t of types(); track t.type) {
                      <button hlmToggleGroupItem type="button" [value]="t.type">
                        <span>{{ label(t.type) }}</span>{{ ' ' }}<span class="text-muted-foreground tabular-nums">{{ t.count }}</span>
                      </button>
                    }
                  </hlm-toggle-group>
                }

                <div class="facts divide-y divide-border/70 border-t border-border/70">
                  @for (fact of rows(); track fact.id) {
                    @let links = distinctCitationLinks(fact);
                    @let people = whoOf(fact);
                    <article class="fact-row grid gap-y-1.5 py-3 sm:grid-cols-[10rem_minmax(0,1fr)] sm:gap-x-5">
                      <div class="fact-date text-xs tabular-nums text-muted-foreground sm:pt-0.5">
                        @if (dateCellText(fact); as dateText) {
                          {{ dateText }}
                        } @else {
                          <span class="italic">Undated</span>
                        }
                      </div>
                      <div class="min-w-0 space-y-1.5">
                        <p class="text-sm leading-snug">
                          <span class="fact-type font-medium text-foreground">{{ label(fact.type) }}</span>
                          @if (people.length > 0) {
                            <span class="text-muted-foreground" aria-hidden="true"> · </span>
                            <span class="fact-who">
                              @for (who of people; track $index; let last = $last) {<a class="no-underline hover:underline" [routerLink]="['/persons', who.personId]">{{ relatedName(who) }}</a>@if (!last) {<span class="text-muted-foreground"> &amp; </span>}}
                            </span>
                          }
                        </p>
                        <div class="fact-citations">
                          @if (links.length === 0) {
                            @if (fact.unsourced) {
                              <span class="text-xs italic text-muted-foreground">no citation</span>
                            }
                          } @else if (links.length === 1 || expanded().has(fact.id)) {
                            <span class="flex flex-wrap gap-1.5">
                              @for (c of links; track c.citationId) {
                                <app-citation-chip
                                  [citationId]="c.citationId"
                                  [linkId]="c.citationLinkId"
                                  [recordDate]="c.recordDate"
                                  [locator]="c.locator"
                                  [sourceTitle]="c.untrusted.sourceTitle"
                                  [recordEvent]="c.recordEvent"
                                />
                              }
                            </span>
                          } @else {
                            <button
                              hlmBtn
                              type="button"
                              variant="ghost"
                              size="xs"
                              class="text-muted-foreground hover:text-foreground -ml-2"
                              (click)="expand(fact.id)"
                            >
                              {{ links.length }} citations
                            </button>
                          }
                        </div>
                      </div>
                    </article>
                  }
                </div>
              }
            </section>

            <aside class="rail min-w-0 border-t border-border pt-6 lg:border-t-0 lg:border-l lg:pt-0 lg:pl-6">
              <section class="space-y-3" aria-labelledby="places-within-heading">
                <header class="flex items-center justify-between gap-2">
                  <h2 id="places-within-heading" class="text-sm font-semibold">Places within</h2>
                  @if (place.children.length > 0) {
                    <span class="text-xs tabular-nums text-muted-foreground">{{ place.children.length }}</span>
                  }
                </header>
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
  private readonly api = inject(ApiService);
  private readonly edits = inject(EditService);
  private readonly dialogs = inject(HlmDialogService);
  private readonly confirmations = inject(Confirmations);
  private readonly toasts = inject(Toasts);
  private readonly router = inject(Router);
  /** Fires when a write has succeeded, so the page loads again. */
  private readonly saved = new Subject<void>();

  protected readonly state = loadByRoute((params) => {
    const requested = params.get('placeId') ?? '';
    return this.api.place(requested).pipe(
      tap((view) => {
        // A merged place's address answers with the place it was merged into: the address follows it.
        if (view.id !== requested) {
          void this.router.navigate(['/places', view.id], { replaceUrl: true });
        }
      }),
    );
  }, this.saved);
  protected readonly ready = readyValue(this.state);

  /** The place shown; the filter, the order and the opened citations start afresh when it changes. */
  private readonly placeId = computed(() => this.ready()?.id);
  protected readonly type = linkedSignal<string | undefined, string | null>({ source: this.placeId, computation: () => null });
  protected readonly ascending = linkedSignal({ source: this.placeId, computation: () => true });
  /** The facts whose citations are all shown as chips. */
  protected readonly expanded = linkedSignal<string | undefined, ReadonlySet<string>>({ source: this.placeId, computation: () => new Set() });

  protected readonly facts = computed(() => this.ready()?.facts ?? []);
  protected readonly types = computed(() => typeCounts(this.facts()));
  /** The active fact-type filter, ignored if the place no longer has multiple types or the chosen type. */
  protected readonly activeType = computed(() => {
    const selected = this.type();
    if (!selected || this.types().length <= 1) {
      return null;
    }
    return this.types().some((t) => t.type === selected) ? selected : null;
  });
  protected readonly rows = computed(() => visibleFacts(this.facts(), this.activeType(), this.ascending()));
  protected readonly counts = computed(() => {
    const place = this.ready();
    return place ? placeCountsText(place.factCount, place.personCount ?? 0, place.citationCount ?? 0, place.children.length) : '';
  });

  protected readonly label = label;
  protected readonly dateCellText = dateCellText;
  protected readonly whoOf = whoOf;
  protected readonly relatedName = relatedName;
  protected readonly distinctCitationLinks = distinctCitationLinks;

  protected setType(next: string | undefined): void {
    this.type.set(next ? next : null);
  }

  protected expand(factId: string): void {
    this.expanded.update((ids) => new Set(ids).add(factId));
  }

  protected childCounts(child: PlaceChildView): string {
    return childCountsText(child.factCount ?? 0, child.personCount ?? 0);
  }

  constructor() {
    namePageWhenLoaded(this.state, 'placeId', (place) => place.untrusted.name);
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
      },
      (keptId) => void this.router.navigate(['/places', keptId]),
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
          parent: parent ? { id: parent.id, name: parent.untrusted.name } : null,
        },
      },
      () => this.saved.next(),
    );
  }
}
