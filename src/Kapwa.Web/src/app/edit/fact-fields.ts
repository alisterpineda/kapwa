import { Component, input, viewChild } from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule } from '@angular/forms';
import { HlmFieldImports } from '@spartan-ng/helm/field';
import { HlmTextarea } from '@spartan-ng/helm/textarea';
import { Observable, of } from 'rxjs';
import { FactBox, valueLabel } from '../core/vocabulary';
import { DateInput } from './date-input';
import { FactValueBox } from './fact-value-box';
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
  imports: [DateInput, FactValueBox, PlacePicker, ReactiveFormsModule, HlmFieldImports, HlmTextarea],
  host: { class: 'block' },
  template: `
    <div hlmFieldGroup [formGroup]="form()">
      @if (shows('value')) {
        <hlm-field>
          <label hlmFieldLabel for="fact-value">{{ valueLabel(type()) }}</label>
          <app-fact-value-box inputId="fact-value" [type]="type()" formControlName="value" />
        </hlm-field>
      }
      @if (shows('date')) {
        <hlm-field>
          <label hlmFieldLabel for="fact-date">Date</label>
          <app-date-input inputId="fact-date" formControlName="date" />
        </hlm-field>
      }
      @if (shows('place')) {
        <app-place-picker />
      }
      <hlm-field>
        <label hlmFieldLabel for="fact-notes">Notes</label>
        <textarea hlmTextarea id="fact-notes" rows="3" formControlName="notes"></textarea>
      </hlm-field>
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
