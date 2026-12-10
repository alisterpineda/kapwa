import { Component, input, viewChild } from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule } from '@angular/forms';
import { HlmInput } from '@spartan-ng/helm/input';
import { HlmLabel } from '@spartan-ng/helm/label';
import { Observable, of } from 'rxjs';
import { FactBox, valueLabel } from '../core/vocabulary';
import { DateInput } from './date-input';
import { PlaceChoice } from './place-choice';
import { PlacePicker } from './place-picker';

/** The boxes that hold a fact's value, date and place. */
export function factFieldsForm(): FormGroup<{
  value: FormControl<string>;
  date: FormControl<string>;
  notes: FormControl<string>;
}> {
  return new FormGroup({
    value: new FormControl('', { nonNullable: true }),
    date: new FormControl('', { nonNullable: true }),
    notes: new FormControl('', { nonNullable: true }),
  });
}

/** The value, date and place of a fact, for the dialog that edits a fact and the one that adds it. */
@Component({
  selector: 'app-fact-fields',
  imports: [DateInput, PlacePicker, ReactiveFormsModule, HlmInput, HlmLabel],
  host: { class: 'grid gap-6' },
  template: `
    <div class="grid gap-6" [formGroup]="form()">
      @if (shows('value')) {
        <div class="grid gap-2">
          <label hlmLabel for="fact-value">{{ valueLabel(type()) }}</label>
          <input hlmInput id="fact-value" type="text" formControlName="value" />
        </div>
      }
      @if (shows('date')) {
        <div class="grid gap-2">
          <label hlmLabel for="fact-date">Date</label>
          <app-date-input inputId="fact-date" formControlName="date" />
        </div>
      }
      @if (shows('place')) {
        <app-place-picker />
      }
      <div class="grid gap-2">
        <label hlmLabel for="fact-notes">Notes</label>
        <textarea hlmInput id="fact-notes" rows="3" formControlName="notes"></textarea>
      </div>
    </div>
  `,
})
export class FactFields {
  readonly form = input.required<ReturnType<typeof factFieldsForm>>();
  /** The fact's type, which decides what its value is called. */
  readonly type = input.required<string>();
  /** The boxes to show: the ones the type uses and any the fact already holds something in. */
  readonly boxes = input.required<readonly FactBox[]>();
  private readonly places = viewChild(PlacePicker);
  private readonly dateInput = viewChild(DateInput);

  protected readonly valueLabel = valueLabel;

  protected shows(box: FactBox): boolean {
    return this.boxes().includes(box);
  }

  /** Starts the place picker on a place that is already chosen, or on none. */
  setPlace(place: PlaceChoice | null): void {
    this.places()?.value.set(place);
  }

  /** The chosen place's ID, or null when none is chosen, after creating it when the user typed a new one. */
  resolvePlace(): Observable<string | null> {
    return this.places()?.resolve() ?? of(null);
  }

  /** Reveals any suppressed inline date error when submission is blocked. */
  revealDateError(): void {
    this.dateInput()?.revealError();
  }
}
