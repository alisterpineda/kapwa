import { Component, computed, inject, linkedSignal, signal } from '@angular/core';
import { toObservable } from '@angular/core/rxjs-interop';
import { Router, RouterLink } from '@angular/router';
import { EMPTY, map } from 'rxjs';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmFieldImports } from '@spartan-ng/helm/field';
import { HlmSkeletonImports } from '@spartan-ng/helm/skeleton';
import { ApiService } from '../core/api.service';
import { TreePersonView } from '../core/models';
import { Loaded, Pair, failedLoad, loadOn } from '../core/route-load';
import { SessionService } from '../core/session.service';
import { ClosestKin, closestKin, yourWord } from '../persons/kinship-lines';
import { personOfHit, relatedName } from '../persons/person-lines';
import { PersonSlot, PickedPerson } from '../persons/person-slot';
import { WidgetCard } from './widget-card';
import { widgetTitle } from './widgets';

/**
 * How two people are related. A reader who has said who they are picks one person and is told here what they are to them;
 * anyone else picks two and goes to the page that compares them.
 */
@Component({
  selector: 'app-how-related-widget',
  imports: [HlmButton, HlmFieldImports, HlmSkeletonImports, PersonSlot, RouterLink, WidgetCard],
  template: `
    @if (selfId(); as selfId) {
      <app-widget-card [heading]="title">
        <app-person-slot label="Person" [person]="first()" [except]="selfId" (picked)="first.set(personOf($event))" />
        <div class="wrap-anywhere" aria-live="polite">
          @if (first(); as person) {
            <div class="mt-3">
              @let current = kin();
              @switch (current.status) {
                @case ('loading') {
                  <hlm-skeleton class="h-5 w-3/4" />
                }
                @case ('ready') {
                  @let kin = current.value;
                  @if (kin === 'same') {
                    <p><a [routerLink]="['/persons', selfId, 'relationship']" [queryParams]="{ to: person.personId }">{{ nameOf(person) }}</a> is possibly the same person as you.</p>
                  } @else if (kin) {
                    <a [routerLink]="['/persons', selfId, 'relationship']" [queryParams]="{ to: person.personId }">{{ nameOf(person) }} is {{ yourWord(kin).toLowerCase() }} {{ kin.kin }}</a>
                  } @else {
                    <p>No relationship found with {{ nameOf(person) }}.</p>
                  }
                }
                @default {
                  <p>Could not work out how you're related.</p>
                }
              }
            </div>
          }
        </div>
      </app-widget-card>
    } @else {
      <app-widget-card heading="How are two people related?">
        <div class="space-y-2">
          <app-person-slot label="First person" [person]="first()" [except]="second()?.personId ?? null" (picked)="first.set(personOf($event))" />
          <app-person-slot label="Second person" [person]="second()" [except]="first()?.personId ?? null" (picked)="second.set(personOf($event))" />
          @if (incomplete()) {
            <hlm-field-error forceShow>Choose two people.</hlm-field-error>
          }
          <button hlmBtn type="button" variant="secondary" (click)="compare()">Compare</button>
        </div>
      </app-widget-card>
    }
  `,
})
export class HowRelatedWidget {
  protected readonly title = widgetTitle('how-related');
  private readonly api = inject(ApiService);
  private readonly router = inject(Router);
  private readonly session = inject(SessionService);

  /** The ID of the person in the tree the reader has said they are, or null while they have not. */
  protected readonly selfId = computed(() => this.session.user()?.personId ?? null);
  /** Who was picked, the only one to pick for a reader who is in the tree themselves. Saying who they are starts afresh. */
  protected readonly first = linkedSignal<string | null, TreePersonView | null>({ source: this.selfId, computation: () => null });
  protected readonly second = signal<TreePersonView | null>(null);
  private readonly pressed = signal(false);
  /** Whether Compare was pressed with someone still to pick. */
  protected readonly incomplete = computed(() => this.pressed() && !(this.first() && this.second()));

  private readonly pair = computed<Pair | null>(() => {
    const id = this.selfId();
    const chosenId = this.first()?.personId;
    return id && chosenId ? { id, chosenId } : null;
  });
  protected readonly kin = loadOn<Pair | null, Loaded<ClosestKin>>(
    toObservable(this.pair),
    (pair) =>
      pair ? this.api.kinship(pair.id, pair.chosenId).pipe(map((view) => ({ status: 'ready', value: closestKin(view) }))) : EMPTY,
    failedLoad,
    { status: 'loading' },
  );

  protected readonly nameOf = relatedName;
  protected readonly yourWord = yourWord;

  /** The person picked, whom a search always found here: neither slot offers the reader themselves. */
  protected personOf({ hit }: PickedPerson): TreePersonView | null {
    return hit && personOfHit(hit);
  }

  protected compare(): void {
    const first = this.first();
    const second = this.second();
    this.pressed.set(true);
    if (first && second) {
      void this.router.navigate(['/persons', first.personId, 'relationship'], { queryParams: { to: second.personId } });
    }
  }
}
