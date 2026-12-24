import { Component, computed, effect, inject, input, signal, untracked } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Params, Router, RouterLink } from '@angular/router';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideChevronDown, lucideChevronUp } from '@ng-icons/lucide';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmToggleGroupImports } from '@spartan-ng/helm/toggle-group';
import { ApiService } from '../core/api.service';
import { label } from '../core/labels';
import { ListPager } from '../core/list-chrome';
import { ListFailed } from '../core/list-failed';
import { ListParams, createListLoader } from '../core/list-loader';
import { parsePage } from '../core/list-query';
import { PlacePageView } from '../core/models';
import { segmentedItem, segmentedTrack } from '../core/segmented';
import { CitationChip } from '../persons/citation-chip';
import { relatedName } from '../persons/person-lines';
import { dateCellText, distinctCitationLinks, whoOf } from './place-lines';

export const placeFactsPageSize = 50;

/** Which facts a place's page lists: those at exactly the place, or also those at every place inside it. */
export type PlaceScope = 'here' | 'within';

/**
 * The facts on a place's page, a page at a time. The type, the date order and the page number are kept in the address, as
 * is the choice of which facts to list, which the page reads and passes in.
 */
@Component({
  selector: 'app-place-facts',
  imports: [ListFailed, RouterLink, NgIcon, HlmButton, HlmToggleGroupImports, CitationChip, ListPager],
  providers: [provideIcons({ lucideChevronDown, lucideChevronUp })],
  host: { class: 'block min-w-0' },
  template: `
    <section class="space-y-3" aria-labelledby="facts-here-heading">
      <header class="flex items-baseline justify-between gap-2">
        <div class="flex min-w-0 flex-wrap items-baseline gap-x-3 gap-y-2">
          <h2 id="facts-here-heading" class="text-sm font-semibold">{{ offersScope() ? 'Facts' : 'Facts here' }}</h2>
          @if (offersScope()) {
            <hlm-toggle-group
              class="facts-scope"
              [class]="segmentedTrack"
              type="single"
              size="sm"
              spacing="0.5"
              [nullable]="false"
              [value]="scope()"
              (valueChange)="setScope($any($event))"
              aria-label="Which facts to show"
            >
              <button hlmToggleGroupItem [class]="segmentedItem" type="button" value="here">
                <span>Here</span>{{ ' ' }}<span class="text-muted-foreground tabular-nums">{{ place().factCount }}</span>
              </button>
              <button hlmToggleGroupItem [class]="segmentedItem" type="button" value="within">
                <span>Including places within</span>{{ ' ' }}<span class="text-muted-foreground tabular-nums">{{ place().withPlacesWithin.factCount }}</span>
              </button>
            </hlm-toggle-group>
          }
        </div>
        @if (sum() > 1) {
          <button
            hlmBtn
            type="button"
            variant="ghost"
            size="xs"
            class="sort-date text-muted-foreground hover:text-foreground shrink-0 gap-1"
            [attr.aria-label]="ascending() ? 'Date, oldest first. Switch to newest first' : 'Date, newest first. Switch to oldest first'"
            (click)="flipOrder()"
          >
            <span>Date</span>
            <ng-icon [name]="ascending() ? 'lucideChevronUp' : 'lucideChevronDown'" class="text-xs" aria-hidden="true" />
          </button>
        }
      </header>

      @let state = loaded();
      @if (state?.failed) {
        <app-list-failed what="the facts" (again)="list.reload()" />
      } @else if (state?.result; as list) {
        @if (sum() === 0) {
          @if (!typeIsMissing()) {
            <p class="text-sm text-muted-foreground">No facts are recorded here.</p>
          }
        } @else {
          @if (list.types.length > 1) {
            <hlm-toggle-group
              class="fact-filters flex-wrap"
              type="single"
              variant="outline"
              size="sm"
              spacing="1"
              [nullable]="false"
              [value]="type() ?? ''"
              (valueChange)="setType($any($event))"
              aria-label="Filter facts by type"
            >
              <button hlmToggleGroupItem type="button" value="">
                <span>All</span>{{ ' ' }}<span class="text-muted-foreground tabular-nums">{{ sum() }}</span>
              </button>
              @for (t of list.types; track t.type) {
                <button hlmToggleGroupItem type="button" [value]="t.type">
                  <span>{{ label(t.type) }}</span>{{ ' ' }}<span class="text-muted-foreground tabular-nums">{{ t.count }}</span>
                </button>
              }
            </hlm-toggle-group>
          }

          @if (list.results.length > 0) {
            <div class="facts divide-y divide-border/70 border-t border-border/70">
              @for (fact of list.results; track fact.id) {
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
                  <div class="@container min-w-0 space-y-1.5">
                    <p class="text-sm leading-snug">
                      <span class="fact-type font-medium text-foreground">{{ label(fact.type) }}</span>
                      @if (people.length > 0) {
                        <span class="text-muted-foreground" aria-hidden="true"> · </span>
                        <span class="fact-who">
                          @for (who of people; track $index; let last = $last) {<a class="no-underline hover:underline" [routerLink]="['/persons', who.personId]">{{ relatedName(who) }}</a>@if (!last) {<span class="text-muted-foreground"> &amp; </span>}}
                        </span>
                      }
                      @if (fact.place && paths().get(fact.place.id); as path) {
                        <span class="text-muted-foreground" aria-hidden="true"> · </span>
                        <a class="fact-place no-underline hover:underline" [routerLink]="['/places', fact.place.id]">{{ path }}</a>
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
          <app-list-pager [page]="list.page" [pageSize]="list.pageSize" [total]="list.total" singular="fact" plural="facts" (pageChange)="goToPage($event)" />
        }
      }
    </section>
  `,
})
export class PlaceFacts {
  readonly place = input.required<PlacePageView>();
  readonly scope = input.required<PlaceScope>();
  /** Whether a place inside this one has a fact, so there is a choice of which facts to list. */
  readonly offersScope = input.required<boolean>();

  private readonly api = inject(ApiService);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly address = toSignal(this.route.queryParamMap, { requireSync: true });

  protected readonly type = computed(() => this.address().get('type') || null);
  protected readonly ascending = computed(() => this.address().get('dir') !== 'desc');
  private readonly page = computed(() => parsePage(this.address()));

  /** What the list is asked for. The place's ID is part of it, so another place's list is never taken for this one's. */
  private readonly params = computed<ListParams>(() => {
    const type = this.type();
    const page = this.page();
    return {
      placeId: this.place().id,
      scope: this.scope(),
      ...(type ? { type } : {}),
      ...(this.ascending() ? {} : { dir: 'desc' }),
      ...(page > 1 ? { page: String(page) } : {}),
      pageSize: String(placeFactsPageSize),
    };
  });

  protected readonly list = createListLoader({
    params: this.params,
    load: ({ placeId, ...query }) => this.api.placeFacts(placeId as string, query),
  });
  protected readonly loaded = this.list.loaded;

  /** How many facts there are of every type, whatever the type filter keeps. */
  protected readonly sum = computed(() => this.loaded()?.result?.types.reduce((sum, t) => sum + t.count, 0) ?? 0);

  /** Whether the list on screen was asked for a type it has no fact of. */
  protected readonly typeIsMissing = computed(() => {
    const list = this.loaded();
    const type = list?.params['type'];
    return !!type && !list?.result?.types.some((t) => t.type === type);
  });

  /** The path of each place inside this one that a listed fact is at, by the place's ID. */
  protected readonly paths = computed(
    () => new Map(this.loaded()?.result?.places.map((place) => [place.id, place.untrusted.names.join(', ')])),
  );

  /** The facts whose citations are all shown as chips. */
  protected readonly expanded = signal<ReadonlySet<string>>(new Set());

  protected readonly segmentedTrack = segmentedTrack;
  protected readonly segmentedItem = segmentedItem;
  protected readonly label = label;
  protected readonly dateCellText = dateCellText;
  protected readonly whoOf = whoOf;
  protected readonly relatedName = relatedName;
  protected readonly distinctCitationLinks = distinctCitationLinks;

  constructor() {
    // The page reads the place again after an edit, which may have changed its facts.
    let shown: PlacePageView | undefined;
    effect(() => {
      const place = this.place();
      if (shown && shown !== place) {
        untracked(() => this.list.reload());
      }
      shown = place;
    });

    // A type the list has no fact of, from an old address or an edit, leaves the address.
    effect(() => {
      if (this.list.current() && this.typeIsMissing()) {
        untracked(() => this.navigate({ type: null, page: null }));
      }
    });
  }

  /** Written to the address even when it is the default, so the address keeps showing this list. */
  protected setScope(scope: PlaceScope): void {
    this.navigate({ scope, page: null });
  }

  protected setType(next: string | undefined): void {
    this.navigate({ type: next || null, page: null });
  }

  protected flipOrder(): void {
    this.navigate({ dir: this.ascending() ? 'desc' : null, page: null });
  }

  protected goToPage(page: number): void {
    this.navigate({ page: page > 1 ? page : null });
  }

  protected expand(factId: string): void {
    this.expanded.update((ids) => new Set(ids).add(factId));
  }

  private navigate(queryParams: Params): void {
    void this.router.navigate([], { relativeTo: this.route, queryParams, queryParamsHandling: 'merge', replaceUrl: true });
  }
}
