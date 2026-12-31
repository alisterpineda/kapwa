import { Component, computed, input, linkedSignal, signal } from '@angular/core';
import { Observable } from 'rxjs';
import { HlmAlertImports } from '@spartan-ng/helm/alert';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmCardImports } from '@spartan-ng/helm/card';
import { writeMessage } from '../core/edit.service';
import { RelatedPersonView, SearchHit } from '../core/models';
import { SaveFooter } from '../core/save-footer';
import { PersonPicker } from '../edit/person-picker';
import { lifeYears, personOfHit, relatedName } from '../persons/person-lines';
import { LinkedPerson } from './linked-person';

let nextId = 0;

/**
 * A settings card that holds one person of the tree, or nobody, and saves the choice as one: it names the person, with
 * buttons to choose someone else or clear the choice, or else shows a search. What says what the choice is for goes
 * inside it, and an element with the attribute `suggested` there stands above the search.
 */
@Component({
  selector: 'app-person-choice-card',
  imports: [HlmAlertImports, HlmButton, HlmCardImports, LinkedPerson, PersonPicker, SaveFooter],
  host: { class: 'block' },
  template: `
    <form hlmCard [attr.aria-labelledby]="headingId" (submit)="$event.preventDefault(); submit()">
      <div hlmCardHeader>
        <h2 hlmCardTitle [id]="headingId">{{ heading() }}</h2>
        <p hlmCardDescription><ng-content /></p>
      </div>

      <div hlmCardContent>
        @if (shown(); as person) {
          <div class="flex flex-wrap items-center justify-between gap-3">
            <app-linked-person [personId]="person.personId" [name]="nameOf(person)" [details]="years()" />
            <div class="flex flex-wrap items-center gap-2">
              <button hlmBtn type="button" variant="outline" size="sm" (click)="chooseAnother()">Choose someone else</button>
              <button hlmBtn type="button" variant="outline" size="sm" (click)="clear()">Clear</button>
            </div>
          </div>
        } @else {
          <div class="max-w-md space-y-4">
            <ng-content select="[suggested]" />
            <app-person-picker [label]="searchLabel()" [describes]="false" (picked)="pick($event)" />
          </div>
        }
        @if (message(); as text) {
          <div hlmAlert variant="destructive" class="mt-4"><p hlmAlertDescription>{{ text }}</p></div>
        }
      </div>

      <div hlmCardFooter>
        <app-save-footer [dirty]="dirty()" [justSaved]="justSaved()" [discardable]="picking() && saved() !== null" (discarded)="discard()">
          <button hlmBtn type="submit" size="sm" [disabled]="!dirty()">Save</button>
        </app-save-footer>
      </div>
    </form>
  `,
})
export class PersonChoiceCard {
  protected readonly headingId = `person-choice-${++nextId}`;
  readonly heading = input.required<string>();
  /** What the search box is called. */
  readonly searchLabel = input('Person');
  /** The person the server gave, or null for nobody. */
  readonly given = input.required<RelatedPersonView | null>();
  /** Keeps the person with the ID, or with null nobody. */
  readonly save = input.required<(personId: string | null) => Observable<void>>();
  /** Words why a save was refused. */
  readonly refusal = input<(error: unknown) => string>(writeMessage);

  /** The person the server last saved or sent, not the choice since; null while nobody is chosen. */
  readonly saved = linkedSignal(() => this.given());
  /** The person entered, which Save sends; null for nobody. */
  private readonly entered = linkedSignal(() => this.given());
  /** Whether the user asked to choose someone else than the person entered, and has not picked one. */
  readonly picking = signal(false);
  /** The person the card names, or null while it shows the search instead. */
  protected readonly shown = computed(() => (this.picking() ? null : this.entered()));
  /** The life years of the person named. */
  protected readonly years = computed(() => lifeYears(this.shown()?.life));
  /** Whether the card holds a choice not yet saved. */
  readonly dirty = computed(() => this.entered()?.personId !== this.saved()?.personId);
  /** Why the last save was refused, or null. */
  protected readonly message = signal<string | null>(null);
  /** Shows a brief Saved indicator right after a save. */
  protected readonly justSaved = signal(false);
  /** Whether Discard was pressed and nothing entered since: a save still being sent then sets the person entered. */
  private discarded = false;

  protected readonly nameOf = relatedName;

  pick(hit: SearchHit): void {
    this.message.set(null);
    this.discarded = false;
    this.entered.set(personOfHit(hit));
    this.picking.set(false);
  }

  /** Opens the search, dropping a pick not yet saved. */
  protected chooseAnother(): void {
    this.message.set(null);
    this.entered.set(this.saved());
    this.picking.set(true);
  }

  protected clear(): void {
    this.message.set(null);
    this.discarded = false;
    this.entered.set(null);
  }

  protected discard(): void {
    this.message.set(null);
    this.justSaved.set(false);
    this.picking.set(false);
    this.discarded = true;
    this.entered.set(this.saved());
  }

  protected submit(): void {
    if (!this.dirty()) {
      return;
    }
    this.message.set(null);
    this.justSaved.set(false);
    this.discarded = false;
    const person = this.entered();
    this.save()(person?.personId ?? null).subscribe({
      next: () => {
        this.saved.set(person);
        // What the user changed while the save was sent stays. An open search and Discard have nothing entered but the
        // person saved.
        if (this.picking() || this.discarded) {
          this.entered.set(person);
        }
        this.justSaved.set(true);
      },
      error: (error: unknown) => this.message.set(this.refusal()(error)),
    });
  }
}
