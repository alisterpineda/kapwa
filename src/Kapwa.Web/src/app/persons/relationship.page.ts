import { NgTemplateOutlet } from '@angular/common';
import { Component, computed, inject } from '@angular/core';
import { toObservable } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router } from '@angular/router';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideArrowLeftRight } from '@ng-icons/lucide';
import { HlmAlertImports } from '@spartan-ng/helm/alert';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmCollapsibleImports } from '@spartan-ng/helm/collapsible';
import { Subject, catchError, map, of, tap, throwError } from 'rxjs';
import { ApiService } from '../core/api.service';
import { joinedList } from '../core/labels';
import { LoadFailed } from '../core/load-failed';
import { MissingRecord } from '../core/missing-record';
import { KinshipView, SearchHit } from '../core/models';
import { Loaded, Pair, failedLoad, loadMergeableByRoute, loadOn, namePageWhenLoaded, pairInAddress, readyValue } from '../core/route-load';
import { serverCode } from '../core/server-message';
import { PersonPicker } from '../edit/person-picker';
import { throughNames } from './kinship-lines';
import { KinshipPath } from './kinship-path';
import { personName, relatedName } from './person-lines';

/** How the two are related, `none` while nobody is chosen. */
type Comparison = { status: 'none' } | Loaded<KinshipView>;

/** Whether the server found the two compared to be one person, as after a merge. */
function isSamePerson(error: unknown): boolean {
  return serverCode(error) === 'invalid_value';
}

/**
 * Says how the person in the address is related to another: the one chosen is named by `to` in the query, and the
 * title gives the closest way the two are related and the path under it shows it. The other ways are listed below,
 * each opening to its own path.
 */
@Component({
  imports: [HlmAlertImports, HlmButton, HlmCollapsibleImports, KinshipPath, LoadFailed, MissingRecord, NgIcon, NgTemplateOutlet, PersonPicker],
  providers: [provideIcons({ lucideArrowLeftRight })],
  template: `
    @switch (state().status) {
      @case ('missing') {
        <app-missing-record kind="persons" />
      }
      @case ('failed') {
        <app-load-failed (again)="again.next()" />
      }
      @case ('ready') {
        @if (ready(); as person) {
          <div class="space-y-6">
            @switch (comparison().status) {
              @case ('loading') {}
              @case ('ready') {
                @if (answer(); as answer) {
                  <h1 class="text-2xl font-semibold tracking-tight leading-tight">{{ answer.title }}</h1>
                  @if (answer.unrelated; as line) {
                    <p class="text-sm">{{ line }}</p>
                  }
                  <div class="flex flex-wrap gap-2">
                    <ng-container [ngTemplateOutlet]="another" />
                    <button hlmBtn type="button" variant="outline" size="sm" class="gap-1.5" (click)="swap(answer.view)">
                      <ng-icon name="lucideArrowLeftRight" class="text-sm" aria-hidden="true" />
                      <span>Swap</span>
                    </button>
                  </div>
                  @if (answer.closest; as closest) {
                    <app-kinship-path [view]="answer.view" [connection]="closest" />
                  }
                  @if (answer.others.length > 0 || answer.more) {
                    <div class="space-y-4">
                      @for (way of answer.others; track $index) {
                        <hlm-collapsible class="block space-y-3">
                          <div class="flex max-w-xl flex-wrap items-center justify-between gap-2">
                            <div class="min-w-0 text-sm wrap-anywhere">
                              <div>{{ way.title }}</div>
                              @if (way.through; as through) {
                                <div class="through text-muted-foreground">{{ through }}</div>
                              }
                            </div>
                            <button hlmCollapsibleTrigger hlmBtn type="button" variant="outline" size="sm">Show path</button>
                          </div>
                          <hlm-collapsible-content class="block">
                            <app-kinship-path [view]="answer.view" [connection]="way.connection" />
                          </hlm-collapsible-content>
                        </hlm-collapsible>
                      }
                      @if (answer.more) {
                        <p class="more-ways text-sm text-muted-foreground">{{ answer.more }}</p>
                      }
                    </div>
                  }
                }
              }
              @default {
                <h1 class="text-2xl font-semibold tracking-tight leading-tight">How is someone related to {{ personName(person) }}?</h1>

                @switch (comparison().status) {
                  @case ('none') {
                    <app-person-picker class="block max-w-md" [describes]="false" [except]="person.id" (picked)="choose($event)" />
                  }
                  @case ('missing') {
                    <div class="flex flex-wrap items-center gap-3">
                      <p class="text-sm">The person you chose is no longer in the tree.</p>
                      <ng-container [ngTemplateOutlet]="another" />
                    </div>
                  }
                  @case ('failed') {
                    <div hlmAlert variant="destructive" role="alert">The relationship could not be loaded. Try again.</div>
                    <ng-container [ngTemplateOutlet]="another" />
                  }
                }
              }
            }
          </div>
        }
      }
    }

    <ng-template #another>
      <button hlmBtn type="button" variant="outline" size="sm" (click)="choose(null)">Choose someone else</button>
    </ng-template>
  `,
})
export class RelationshipPage {
  private readonly api = inject(ApiService);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  /** Fires when the user asks again after the person failed to load. */
  protected readonly again = new Subject<void>();

  // The ID of a merged person leads to the same page of the person kept, with the same person chosen.
  protected readonly state = loadMergeableByRoute(
    'personId',
    (id) => this.api.person(id),
    (keptId) =>
      void this.router.navigate(['/persons', keptId, 'relationship'], { queryParamsHandling: 'preserve', replaceUrl: true }),
    this.again,
  );
  protected readonly ready = readyValue(this.state);

  /** Whom to compare: the person of the address once loaded, and the one chosen; null while either is wanting. */
  private readonly pair = pairInAddress(this.ready, 'personId', 'to');

  protected readonly comparison = loadOn<Pair | null, Comparison>(
    toObservable(this.pair),
    (pair) => (pair ? this.kinship(pair) : of<Comparison>({ status: 'none' })),
    failedLoad,
    { status: 'loading' },
  );

  /**
   * What an answer shows: the title, the line under it when nothing links the two, the closest way, the further ones,
   * and how many more are left out.
   */
  protected readonly answer = computed(() => {
    const comparison = this.comparison();
    if (comparison.status !== 'ready') {
      return null;
    }
    const view = comparison.value;
    const name = (personId: string) => relatedName(view.people.find((p) => p.personId === personId)!);
    const person = name(view.personId);
    const other = name(view.otherPersonId);
    const [closest, ...further] = view.connections;
    return {
      view,
      title: closest ? `${other} is ${person}'s ${closest.kin}` : 'No relationship found in the tree',
      unrelated: closest ? null : `Nothing recorded links ${person} and ${other} by a shared ancestor or through one couple.`,
      closest,
      others: further.map((connection) => {
        const through = throughNames(view, connection);
        return {
          connection,
          title: `Also ${person}'s ${connection.kin}`,
          through: through.length > 0 ? `Through ${joinedList(through)}` : null,
        };
      }),
      more: view.more > 0 ? `And ${view.more} more ${view.more === 1 ? 'way' : 'ways'}.` : null,
    };
  });

  protected readonly personName = personName;

  constructor() {
    namePageWhenLoaded(this.state, 'personId', personName);
  }

  /** Puts the person chosen in the address, or takes out the one there. */
  protected choose(hit: SearchHit | null): void {
    void this.router.navigate([], { relativeTo: this.route, queryParams: { to: hit?.id ?? null } });
  }

  /** Goes to the other person's page of this kind, with this one chosen. */
  protected swap(view: KinshipView): void {
    void this.router.navigate(['/persons', view.otherPersonId, 'relationship'], { queryParams: { to: view.personId } });
  }

  /**
   * How the two are related. A merged person chosen answers as the person kept, whose ID then takes theirs in the
   * address. When both are one person, nobody is left to compare with: the address drops the one chosen.
   */
  private kinship({ id, chosenId }: Pair) {
    return this.api.kinship(id, chosenId).pipe(
      tap((view) => {
        if (view.otherPersonId !== chosenId) {
          void this.router.navigate([], { relativeTo: this.route, queryParams: { to: view.otherPersonId }, replaceUrl: true });
        }
      }),
      map((value): Comparison => ({ status: 'ready', value })),
      catchError((error: unknown) => {
        if (!isSamePerson(error)) {
          return throwError(() => error);
        }
        void this.router.navigate([], { relativeTo: this.route, queryParams: { to: null }, replaceUrl: true });
        return of<Comparison>({ status: 'none' });
      }),
    );
  }
}
