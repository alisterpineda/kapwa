import { Component, afterNextRender, inject, viewChild } from '@angular/core';
import { ReactiveFormsModule } from '@angular/forms';
import { BrnDialogRef, injectBrnDialogContext } from '@spartan-ng/brain/dialog';
import { HlmAlert } from '@spartan-ng/helm/alert';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmDialogImports } from '@spartan-ng/helm/dialog';
import { EditService } from '../core/edit.service';
import { label } from '../core/labels';
import { FactView } from '../core/models';
import { maritalStatuses } from '../core/vocabulary';
import { FactFields, factFieldsForm } from './fact-fields';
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
  notes: string | null;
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
    notes: fact.untrusted.notes,
  };
}

/** Edits a fact's value, date and place. Closes with `true` once the server has saved them. */
@Component({
  selector: 'app-fact-dialog',
  imports: [FactFields, ReactiveFormsModule, HlmAlert, HlmButton, HlmDialogImports],
  host: { class: 'grid gap-6' },
  template: `
    <hlm-dialog-header>
      <h2 hlmDialogTitle>Edit {{ label(context.type).toLowerCase() }}</h2>
    </hlm-dialog-header>
    <form class="grid gap-6" novalidate [formGroup]="form" (submit)="save($event)">
      <app-fact-fields [form]="form" [type]="context.type" />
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
  protected readonly label = label;
  private readonly fields = viewChild.required(FactFields);

  protected readonly form = factFieldsForm();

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
      notes: fact.notes ?? '',
    });
    // The picker exists once the view is built.
    afterNextRender(() => this.fields().setPlace(fact.place));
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
        placeId: this.fields().placeId(),
        notes: textOrNull(form.notes),
      }),
      () => this.ref.close(true),
    );
  }
}
