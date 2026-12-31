import { Component, inject, signal, viewChild } from '@angular/core';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { BrnDialogRef, injectBrnDialogContext } from '@spartan-ng/brain/dialog';
import { HlmFieldImports } from '@spartan-ng/helm/field';
import { HlmNativeSelectImports } from '@spartan-ng/helm/native-select';
import { switchMap } from 'rxjs';
import { EditService } from '../core/edit.service';
import { label } from '../core/labels';
import { factBoxes, factTypeDefinitions } from '../core/vocabulary';
import { CitationChooser } from '../edit/citation-chooser';
import { EditDialog, trackChanges } from '../edit/dialog-changes';
import { EditDialogShell } from '../edit/edit-dialog-shell';
import { SavesWhileOpen } from '../edit/open-dialog';
import { FactFields, factFieldsForm } from '../edit/fact-fields';
import { SaveState } from '../edit/save-state';

export interface AddFactContext {
  personId: string;
  /** Who the fact is added to, as the dialog's title names them. */
  personName: string;
  /** The fact type the dialog opens on, which can still be changed there. */
  type: string;
}

/** The fact types a person can be given on their own page: every one about a single person, so none of a couple's, such as marriage. */
export const personFactTypes = factTypeDefinitions.filter((definition) => definition.people === 'each').map((definition) => definition.type);

/** Adds a fact about a person, cited by the citations chosen. Closes with `true` once the server has saved it. */
@Component({
  selector: 'app-add-fact-dialog',
  imports: [CitationChooser, EditDialogShell, FactFields, ReactiveFormsModule, HlmFieldImports, HlmNativeSelectImports],
  template: `
    <app-edit-dialog-shell
      [title]="'Add fact to ' + context.personName"
      [message]="message()"
      [saving]="saving()"
      (saved)="save($event)"
      (cancelled)="ref.close(undefined)"
    >
      <div class="contents" [formGroup]="form">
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
      </div>
    </app-edit-dialog-shell>
  `,
})
export class AddFactDialog implements EditDialog {
  private readonly edits = inject(EditService);
  protected readonly ref = inject<BrnDialogRef<boolean>>(BrnDialogRef);
  protected readonly context = injectBrnDialogContext<AddFactContext & SavesWhileOpen>();
  private readonly chooser = viewChild.required(CitationChooser);
  private readonly fields = viewChild.required(FactFields);

  protected readonly label = label;
  protected readonly types = personFactTypes;
  protected readonly people = [{ id: this.context.personId, name: this.context.personName }];

  protected readonly form = factFieldsForm();
  protected readonly typeControl = new FormControl(this.context.type, { nonNullable: true });
  protected readonly type = signal(this.context.type);
  protected readonly boxes = signal(factBoxes(this.context.type));

  private readonly write = new SaveState();
  protected readonly saving = this.write.saving;
  protected readonly message = this.write.message;
  readonly changes = trackChanges(
    () => [this.typeControl.value, this.fields().entered(), this.chooser().entered()],
    this.write.saving,
  );

  constructor() {
    this.typeControl.valueChanges.subscribe((type) => {
      this.type.set(type);
      this.boxes.set(factBoxes(type));
      this.form.patchValue({ value: '', militaryForce: '', unit: '', rank: '' });
    });
  }

  protected save(event: Event): void {
    event.preventDefault();
    const fact = this.fields().newFact(this.type());
    if (!fact) {
      return;
    }
    const citations = this.chooser().value();
    this.write.run(
      fact.pipe(
        switchMap((f) => this.edits.addPersonFact(this.context.personId, { ...f, ...(citations.length > 0 ? { citations } : {}) })),
      ),
      () => this.ref.close(true),
    );
  }
}
