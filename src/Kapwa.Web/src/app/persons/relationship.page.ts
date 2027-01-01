import { Component, computed, inject, linkedSignal, signal } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router } from '@angular/router';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideArrowLeftRight } from '@ng-icons/lucide';
import { HlmAlertImports } from '@spartan-ng/helm/alert';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmToggleGroupImports } from '@spartan-ng/helm/toggle-group';
import { Subject, catchError, map, merge, of, tap, throwError } from 'rxjs';
import { ApiService } from '../core/api.service';
import { listSeparator } from '../core/labels';
import { LoadFailed } from '../core/load-failed';
import { MissingRecord } from '../core/missing-record';
import { KinshipConnectionView, KinshipView, PersonView, SearchHit, TreePersonView } from '../core/models';
import { Loaded, Pair, failedLoad, loadMergeableByRoute, loadOn, namePageWhenLoaded, pairInAddress, readyValue } from '../core/route-load';
import { serverCode } from '../core/server-message';
import { SessionService } from '../core/session.service';
import { KinBox } from './kin-box';
import { kinReason, kinTitle, matchReason, mayBeSame, nameIn, restsOnMatch, sameReason, wayLabels } from './kinship-lines';
import { KinshipChart } from './kinship-chart';
import { KinshipPath } from './kinship-path';
import { lifeOf, personName, personOfHit } from './person-lines';
import { PersonSlot, PickedPerson } from './person-slot';

/** How the two are related, `none` while nobody is chosen. */
type Comparison = { status: 'none' } | Loaded<KinshipView>;

/** Whether the server found the two compared to be one person, as after a merge. */
function isSamePerson(error: unknown): boolean {
  return serverCode(error) === 'invalid_value';
}

/** Why one way holds: what the title leaves out, and which people have to be the same. */
function wayReasons(view: KinshipView, connection: KinshipConnectionView): string[] {
  return [kinReason(view, connection), matchReason(view, connection)].filter((reason) => reason !== null);
}

/** A person as a slot shows them, from their own page's read. */
function pictured(person: PersonView): TreePersonView {
  return {
    personId: person.id,
    sex: person.sex,
    untrusted: { nameAsWritten: person.names[0]?.untrusted?.nameAsWritten ?? null },
    life: lifeOf(person),
    photoKey: person.photo?.key ?? null,
  };
}

/**
 * Says how the person in the address is related to another, whom `to` names in the query. The two stand in a slot each on
 * top, where either can be changed, and stay there whatever is below: the question while nobody is chosen, and then the
 * answer, why it is so and a chart of every way they are related, any one of which can be picked out.
 */
@Component({
  imports: [HlmAlertImports, HlmButton, HlmToggleGroupImports, KinBox, KinshipChart, KinshipPath, LoadFailed, MissingRecord, NgIcon, PersonSlot],
  providers: [provideIcons({ lucideArrowLeftRight })],
  template: `
    @switch (state().status) {
      @case ('missing') {
        <app-missing-record kind="persons" />
      }
      @case ('failed') {
        <app-load-failed (again)="again.next()" />
      }
      @default {
        <div class="@container space-y-6">
          <div class="grid items-center gap-2 @md:grid-cols-[minmax(0,1fr)_auto_minmax(0,1fr)]">
            <app-person-slot class="person" [person]="person()" [loading]="!person()" label="Person" [except]="chosenId()" [selfId]="selfId()" (picked)="replace($event)" />
            <button hlmBtn type="button" variant="outline" size="icon" class="swap justify-self-center" aria-label="Swap" [disabled]="!other()" (click)="swap()">
              <ng-icon name="lucideArrowLeftRight" class="rotate-90 @md:rotate-0" aria-hidden="true" />
            </button>
            <app-person-slot
              class="other"
              label="Related to"
              [person]="other()"
              [loading]="reading()"
              [except]="personId()"
              [selfId]="selfId()"
              (picked)="choose($event)"
            />
          </div>

          @if (ready(); as person) {
            @switch (comparison().status) {
              @case ('none') {
                <h1 class="text-2xl font-semibold tracking-tight leading-tight wrap-anywhere">How is someone related to {{ personName(person) }}?</h1>
                <div class="outline-chart hidden @md:block">
                  <div class="mx-auto flex h-14 w-56 items-center justify-center rounded-lg border border-dashed text-sm text-muted-foreground">Shared ancestors</div>
                  <div class="relative h-8" aria-hidden="true">
                    <div class="absolute left-1/2 h-4 border-l border-dashed border-input"></div>
                    <div class="absolute inset-x-1/4 top-4 h-4 rounded-t-lg border border-b-0 border-dashed border-input"></div>
                  </div>
                  <div class="grid grid-cols-2 justify-items-center">
                    <app-kin-box class="h-14 w-56 max-w-full" [person]="pictured(person)" [compared]="true" />
                    <div class="flex h-14 w-56 max-w-full items-center justify-center rounded-lg border border-dashed text-sm text-muted-foreground">Someone else</div>
                  </div>
                </div>
              }
              @case ('missing') {
                <p class="text-sm" role="status">The person you chose is no longer in the tree. Choose someone else.</p>
              }
              @case ('failed') {
                <div hlmAlert variant="destructive"><p hlmAlertDescription>The relationship could not be loaded.</p></div>
                <button hlmBtn type="button" variant="outline" size="sm" (click)="askAgain.next()">Try again</button>
              }
              @case ('ready') {
                @if (answer(); as answer) {
                  <div class="space-y-1.5">
                    <h1 class="text-2xl font-semibold tracking-tight leading-tight wrap-anywhere">
                      @if (answer.title; as title) {
                        {{ title.start }} @for (kin of title.kin; track kin) {{{ separator($index, $count) }}<span class="text-primary">{{ kin }}</span>}
                      } @else {
                        {{ answer.same ? 'Possibly the same person' : 'No relationship found in the tree' }}
                      }
                    </h1>
                    @for (reason of answer.titleReasons; track reason) {
                      <p class="reason text-sm text-muted-foreground wrap-anywhere">{{ reason }}</p>
                    }
                  </div>
                  @if (answer.ways.length > 1) {
                    <hlm-toggle-group
                      class="ways hidden flex-wrap @md:flex"
                      type="single"
                      variant="outline"
                      size="sm"
                      spacing="2"
                      [value]="way()"
                      (valueChange)="pickWay($any($event))"
                      aria-label="Pick out one way they are related"
                    >
                      @for (label of answer.ways; track $index) {
                        <button hlmToggleGroupItem type="button" class="h-auto min-h-7 shrink justify-start whitespace-normal py-1 text-left wrap-anywhere" [value]="$index">
                          <span>{{ label.kin }}@if (label.through) {<span class="font-normal text-muted-foreground">{{ ' ' + label.through }}</span>}</span>
                        </button>
                      }
                    </hlm-toggle-group>
                  }
                  @if (answer.ways.length > 0) {
                    <app-kinship-chart class="hidden @md:block" [view]="answer.view" [picked]="way()" />
                    <div class="kinship-steps space-y-8 @md:hidden">
                      @for (connection of answer.view.connections; track $index) {
                        <section class="space-y-4">
                          @if (answer.ways.length > 1) {
                            <div class="space-y-1 wrap-anywhere">
                              <h2 class="text-sm font-medium">{{ answer.ways[$index].kin }}@if (answer.ways[$index].through; as through) {<span class="font-normal text-muted-foreground">{{ ' ' + through }}</span>}</h2>
                              @for (reason of answer.wayReasons[$index]; track reason) {
                                <p class="text-sm text-muted-foreground">{{ reason }}</p>
                              }
                            </div>
                          }
                          <app-kinship-path [view]="answer.view" [connection]="connection" />
                        </section>
                      }
                    </div>
                  }
                }
              }
            }
          }
        </div>
      }
    }
  `,
})
export class RelationshipPage {
  private readonly api = inject(ApiService);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  private readonly session = inject(SessionService);
  /** Fires when the user asks again after the person failed to load. */
  protected readonly again = new Subject<void>();
  /** Fires when the user asks again after the relationship failed to load. */
  protected readonly askAgain = new Subject<void>();

  /** Everyone read or chosen here so far, by ID, so a slot can show who it holds before their answer arrives. */
  private readonly known = signal<Record<string, TreePersonView>>({});

  // The ID of a merged person leads to the same page of the person kept, with the same person chosen.
  protected readonly state = loadMergeableByRoute(
    'personId',
    (id) => this.api.person(id).pipe(tap((person) => this.learn([pictured(person)]))),
    (keptId) =>
      void this.router.navigate(['/persons', keptId, 'relationship'], { queryParamsHandling: 'preserve', replaceUrl: true }),
    this.again,
  );
  protected readonly ready = readyValue(this.state);

  private readonly params = toSignal(this.route.paramMap, { requireSync: true });
  private readonly query = toSignal(this.route.queryParamMap, { requireSync: true });
  protected readonly personId = computed(() => this.params().get('personId')!);
  protected readonly chosenId = computed(() => this.query().get('to'));
  /** The person in the tree the user has said they are, and null while they have not. */
  protected readonly selfId = computed(() => this.session.user()?.personId ?? null);

  /** Whom to compare: the person of the address once loaded, and the one chosen; null while either is wanting. */
  private readonly pair = pairInAddress(this.ready, 'personId', 'to');

  protected readonly comparison = loadOn<Pair | null, Comparison>(
    merge(toObservable(this.pair), this.askAgain.pipe(map(() => this.pair()))),
    (pair) => (pair ? this.kinship(pair) : of<Comparison>({ status: 'none' })),
    failedLoad,
    { status: 'loading' },
  );

  /** Who the slots hold; null while nobody is chosen, the one chosen is gone or a person is still being read. */
  protected readonly person = computed(() => this.known()[this.personId()] ?? null);
  protected readonly other = computed(() => {
    const id = this.chosenId();
    return id && this.comparison().status !== 'missing' ? (this.known()[id] ?? null) : null;
  });

  /** Whether someone is chosen whom nothing is known of yet, nor that they are gone. */
  protected readonly reading = computed(() => {
    const status = this.comparison().status;
    return !!this.chosenId() && !this.other() && (status === 'loading' || status === 'none');
  });

  /** The way picked out on the chart, by its place in the answer; null while all show alike, as at first. */
  protected readonly way = linkedSignal<Comparison, number | null>({ source: this.comparison, computation: () => null });

  /** What an answer shows: the title, why it is so, and a label and the reasons for each way. */
  protected readonly answer = computed(() => {
    const comparison = this.comparison();
    if (comparison.status !== 'ready') {
      return null;
    }
    const view = comparison.value;
    return {
      view,
      title: view.connections.length > 0 ? kinTitle(view) : null,
      same: mayBeSame(view),
      titleReasons: this.titleReasons(view),
      ways: wayLabels(view),
      wayReasons: view.connections.map((connection) => wayReasons(view, connection)),
    };
  });

  protected readonly pictured = pictured;
  protected readonly personName = personName;
  protected readonly separator = listSeparator;

  constructor() {
    namePageWhenLoaded(this.state, 'personId', personName);
  }

  /** Puts another person in the first slot, beside the one chosen. */
  protected replace({ id, hit }: PickedPerson): void {
    this.learnHit(hit);
    void this.router.navigate(['/persons', id, 'relationship'], { queryParamsHandling: 'preserve' });
  }

  /** Puts a person in the second slot. */
  protected choose({ id, hit }: PickedPerson): void {
    this.learnHit(hit);
    void this.router.navigate([], { relativeTo: this.route, queryParams: { to: id } });
  }

  /** Goes to the other person's page of this kind, with this one chosen. */
  protected swap(): void {
    void this.router.navigate(['/persons', this.chosenId(), 'relationship'], { queryParams: { to: this.personId() } });
  }

  /** Picks out one way, or none when the one picked is clicked again. */
  protected pickWay(way: number | null | undefined): void {
    this.way.set(way ?? null);
  }

  /**
   * The lines under the title: why the way picked out, or the only one, holds, or else how many ways there are, and whether
   * the two may be the same person.
   */
  private titleReasons(view: KinshipView): string[] {
    const same = sameReason(view);
    if (view.connections.length === 0) {
      return [same ?? this.noneReason(view)];
    }
    const picked = view.connections.length === 1 ? 0 : this.way();
    const reasons = picked === null ? [this.countReason(view)] : wayReasons(view, view.connections[picked]);
    return same ? [...reasons, same] : reasons;
  }

  private noneReason(view: KinshipView): string {
    return `Nothing recorded links ${nameIn(view, view.personId)} and ${nameIn(view, view.otherPersonId)} by a shared ancestor or through one couple.`;
  }

  private countReason({ connections, more }: KinshipView): string {
    const possible = connections.filter(restsOnMatch).length;
    const shown = more > 0 ? `, of which the closest ${connections.length} show` : '';
    return `They are related in ${connections.length + more} ways${shown}${possible > 0 ? `, ${possible} of them only if two people are the same` : ''}.`;
  }

  private learn(people: TreePersonView[]): void {
    this.known.update((known) => ({ ...known, ...Object.fromEntries(people.map((p) => [p.personId, p])) }));
  }

  /** Keeps what a search says of a person, unless more is known of them already. */
  private learnHit(hit: SearchHit | null): void {
    if (hit && !this.known()[hit.id]) {
      this.learn([personOfHit(hit)]);
    }
  }

  /**
   * How the two are related. A merged person chosen answers as the person kept, whose ID then takes theirs in the
   * address. When both are one person, nobody is left to compare with: the address drops the one chosen.
   */
  private kinship({ id, chosenId }: Pair) {
    return this.api.kinship(id, chosenId).pipe(
      tap((view) => {
        this.learn(view.people);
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
