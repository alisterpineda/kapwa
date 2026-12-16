import { Component, inject, signal, viewChild } from '@angular/core';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { BrnDialogRef, injectBrnDialogContext } from '@spartan-ng/brain/dialog';
import { HlmAlert } from '@spartan-ng/helm/alert';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmDialogImports } from '@spartan-ng/helm/dialog';
import { HlmFieldImports } from '@spartan-ng/helm/field';
import { HlmNativeSelectImports } from '@spartan-ng/helm/native-select';
import { switchMap } from 'rxjs';
import { readableDate } from '../core/dates';
import { EditService } from '../core/edit.service';
import { label } from '../core/labels';
import { NewPersonFact } from '../core/models';
import { factBoxes, factTypeDefinitions } from '../core/vocabulary';
import { CitationChooser } from '../edit/citation-chooser';
import { SavesWhileOpen } from '../edit/open-dialog';
import { FactFields, factFieldsForm } from '../edit/fact-fields';
import { SaveState, textOrNull } from '../edit/save-state';

export interface AddFactContext {
  personId: string;
  /** Who the fact is added to, as the dialog's title names them. */
  personName: string;
}

/** The fact types a person can be given on their own page: every one about a single person, so not marriage. */
const types = factTypeDefinitions.filter((definition) => definition.people === 'each').map((definition) => definition.type);

/** Adds a fact about a person, cited by the citations chosen. Closes with `true` once the server has saved it. */
@Component({
  selector: 'app-add-fact-dialog',
  imports: [CitationChooser, FactFields, ReactiveFormsModule, HlmAlert, HlmButton, HlmFieldImports, HlmNativeSelectImports, HlmDialogImports],
  host: { class: 'grid gap-6' },
  template: `
    <hlm-dialog-header>
      <h2 hlmDialogTitle>Add fact to {{ context.personName }}</h2>
    </hlm-dialog-header>
    <form hlmFieldGroup novalidate [formGroup]="form" (submit)="save($event)">
      <hlm-field>
        <label hlmFieldLabel for="add-fact-type">Type</label>
        <hlm-native-select selectId="add-fact-type" [formControl]="typeControl">
          @for (option of types; track option) {
            <option hlmNativeSelectOption [value]="option">{{ label(option) }}</option>
          }
        </hlm-native-select>
      </hlm-field>
      <app-fact-fields [form]="form" [type]="type()" [boxes]="boxes()" />
      <app-citation-chooser [people]="people" (wrote)="context.savedWhileOpen?.()" />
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
export class AddFactDialog {
  private readonly edits = inject(EditService);
  protected readonly ref = inject<BrnDialogRef<boolean>>(BrnDialogRef);
  protected readonly context = injectBrnDialogContext<AddFactContext & SavesWhileOpen>();
  private readonly chooser = viewChild.required(CitationChooser);
  private readonly fields = viewChild.required(FactFields);

  protected readonly label = label;
  protected readonly types = types;
  protected readonly people = [{ id: this.context.personId, name: this.context.personName }];

  protected readonly form = factFieldsForm();
  protected readonly typeControl = new FormControl(types[0], { nonNullable: true });
  protected readonly type = signal(types[0]);
  protected readonly boxes = signal(factBoxes(types[0]));

  private readonly write = new SaveState();
  protected readonly saving = this.write.saving;
  protected readonly message = this.write.message;

  constructor() {
    this.typeControl.valueChanges.subscribe((type) => {
      this.type.set(type);
      this.boxes.set(factBoxes(type));
      this.form.controls.value.setValue('');
    });
  }

  protected save(event: Event): void {
    event.preventDefault();
    const date = textOrNull(this.form.controls.date.value);
    if (date !== null && readableDate(date) === null) {
      this.fields().revealDateError();
      return;
    }
    const type = this.type();
    const citations = this.chooser().value();
    const fact = (placeId: string | null): NewPersonFact => ({
      type,
      value: this.boxes().includes('value') ? textOrNull(this.form.controls.value.value) : null,
      date,
      placeId,
      notes: textOrNull(this.form.controls.notes.value),
      ...(citations.length > 0 ? { citations } : {}),
    });
    this.write.run(
      this.fields()
        .resolvePlace()
        .pipe(switchMap((placeId) => this.edits.addPersonFact(this.context.personId, fact(placeId)))),
      () => this.ref.close(true),
    );
  }
}
