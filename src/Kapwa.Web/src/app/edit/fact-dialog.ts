import { Component, afterNextRender, inject, viewChild } from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule } from '@angular/forms';
import { BrnDialogRef, injectBrnDialogContext } from '@spartan-ng/brain/dialog';
import { HlmAlert } from '@spartan-ng/helm/alert';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmDialogImports } from '@spartan-ng/helm/dialog';
import { HlmInput } from '@spartan-ng/helm/input';
import { HlmLabel } from '@spartan-ng/helm/label';
import { HlmNativeSelectImports } from '@spartan-ng/helm/native-select';
import { EditService } from '../core/edit.service';
import { label } from '../core/labels';
import { FactView } from '../core/models';
import { maritalStatuses } from '../core/vocabulary';
import { PlacePicker } from './place-picker';
import { SaveState, textOrNull } from './save-state';

export interface FactContext {
  factId: string;
  /** The fact's type, which decides whether the value is a text box or the marital statuses. */
  type: string;
  value: string | null;
  dateAsWritten: string | null;
  /** The date as the server words it, which is what the date box takes. */
  date: string | null;
  placeAsWritten: string | null;
  place: { id: string; name: string } | null;
}

/** What the dialog starts from for a fact the page holds. */
export function factContext(fact: FactView): FactContext {
  return {
    factId: fact.id,
    type: fact.type,
    value: fact.untrusted.value,
    dateAsWritten: fact.untrusted.dateAsWritten,
    date: fact.date?.normalized ?? null,
    placeAsWritten: fact.untrusted.placeAsWritten,
    place: fact.place ? { id: fact.place.id, name: fact.place.untrusted.name } : null,
  };
}

/** Edits a fact's value, date and place. Closes with `true` once the server has saved them. */
@Component({
  selector: 'app-fact-dialog',
  imports: [PlacePicker, ReactiveFormsModule, HlmAlert, HlmButton, HlmInput, HlmLabel, HlmNativeSelectImports, HlmDialogImports],
  host: { class: 'grid gap-6' },
  template: `
    <hlm-dialog-header>
      <h2 hlmDialogTitle>Edit {{ label(context.type).toLowerCase() }}</h2>
    </hlm-dialog-header>
    <form class="grid gap-6" novalidate [formGroup]="form" (submit)="save($event)">
      <div class="grid gap-2">
        <label hlmLabel for="fact-value">Value</label>
        @if (context.type === 'marital_status') {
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
      @if (message(); as text) {
        <div hlmAlert variant="destructive" role="alert">{{ text }}</div>
      }
      <hlm-dialog-footer>
        <button hlmBtn type="button" variant="outline" (click)="ref.close(undefined)">Cancel</button>
        <button hlmBtn type="submit" [disabled]="saving()">Save</button>
      </hlm-dialog-footer>
    </form>
  `,
})
export class FactDialog {
  private readonly edits = inject(EditService);
  protected readonly ref = inject<BrnDialogRef<boolean>>(BrnDialogRef);
  protected readonly context = injectBrnDialogContext<FactContext>();
  private readonly places = viewChild.required(PlacePicker);

  protected readonly label = label;
  protected readonly statuses = maritalStatuses;

  protected readonly form = new FormGroup({
    value: new FormControl('', { nonNullable: true }),
    dateAsWritten: new FormControl('', { nonNullable: true }),
    date: new FormControl('', { nonNullable: true }),
    placeAsWritten: new FormControl('', { nonNullable: true }),
  });

  private readonly write = new SaveState();
  protected readonly saving = this.write.saving;
  protected readonly message = this.write.message;

  constructor() {
    const fact = this.context;
    const value = fact.value ?? '';
    this.form.setValue({
      value: fact.type === 'marital_status' && !maritalStatuses.includes(value) ? maritalStatuses[0] : value,
      dateAsWritten: fact.dateAsWritten ?? '',
      date: fact.date ?? '',
      placeAsWritten: fact.placeAsWritten ?? '',
    });
    // The picker exists once the view is built.
    afterNextRender(() => this.places().set(fact.place));
  }

  protected save(event: Event): void {
    event.preventDefault();
    const form = this.form.getRawValue();
    this.write.run(
      this.edits.updateFact(this.context.factId, {
        value: textOrNull(form.value),
        dateAsWritten: textOrNull(form.dateAsWritten),
        date: textOrNull(form.date),
        placeAsWritten: textOrNull(form.placeAsWritten),
        placeId: this.places().value(),
      }),
      () => this.ref.close(true),
    );
  }
}
