import { Component, input, viewChild } from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule } from '@angular/forms';
import { HlmInput } from '@spartan-ng/helm/input';
import { HlmLabel } from '@spartan-ng/helm/label';
import { HlmNativeSelectImports } from '@spartan-ng/helm/native-select';
import { label } from '../core/labels';
import { maritalStatuses } from '../core/vocabulary';
import { PickedPlace, PlacePicker } from './place-picker';

/** The boxes that hold a fact's value, date and place. */
export function factFieldsForm(): FormGroup<{
  value: FormControl<string>;
  dateAsWritten: FormControl<string>;
  date: FormControl<string>;
  placeAsWritten: FormControl<string>;
  notes: FormControl<string>;
}> {
  return new FormGroup({
    value: new FormControl('', { nonNullable: true }),
    dateAsWritten: new FormControl('', { nonNullable: true }),
    date: new FormControl('', { nonNullable: true }),
    placeAsWritten: new FormControl('', { nonNullable: true }),
    notes: new FormControl('', { nonNullable: true }),
  });
}

/** The value, date and place of a fact, for the dialog that edits a fact and the one that adds it. */
@Component({
  selector: 'app-fact-fields',
  imports: [PlacePicker, ReactiveFormsModule, HlmInput, HlmLabel, HlmNativeSelectImports],
  host: { class: 'grid gap-6' },
  template: `
    <div class="grid gap-6" [formGroup]="form()">
      <div class="grid gap-2">
        <label hlmLabel for="fact-value">Value</label>
        @if (type() === 'marital_status') {
          <hlm-native-select selectId="fact-value" formControlName="value">
            @for (status of statuses; track status) {
              <option hlmNativeSelectOption [value]="status">{{ label(status) }}</option>
            }
          </hlm-native-select>
        } @else {
          <input hlmInput id="fact-value" type="text" formControlName="value" />
        }
      </div>
      <div class="grid gap-2">
        <label hlmLabel for="fact-date-as-written">Date as written</label>
        <input hlmInput id="fact-date-as-written" type="text" formControlName="dateAsWritten" />
      </div>
      <div class="grid gap-2">
        <label hlmLabel for="fact-date">Date</label>
        <input hlmInput id="fact-date" type="text" formControlName="date" />
      </div>
      <div class="grid gap-2">
        <label hlmLabel for="fact-place-as-written">Place as written</label>
        <input hlmInput id="fact-place-as-written" type="text" formControlName="placeAsWritten" />
      </div>
      <app-place-picker />
      <div class="grid gap-2">
        <label hlmLabel for="fact-notes">Notes</label>
        <textarea hlmInput id="fact-notes" rows="3" formControlName="notes"></textarea>
      </div>
    </div>
  `,
})
export class FactFields {
  readonly form = input.required<ReturnType<typeof factFieldsForm>>();
  /** The fact's type, which decides whether the value is a text box or the marital statuses. */
  readonly type = input.required<string>();
  private readonly places = viewChild.required(PlacePicker);

  protected readonly label = label;
  protected readonly statuses = maritalStatuses;

  /** Starts the place picker on a place that is already chosen, or on none. */
  setPlace(place: PickedPlace | null): void {
    this.places().set(place);
  }

  /** The chosen place's ID, or null when none is chosen. */
  placeId(): string | null {
    return this.places().value();
  }
}
