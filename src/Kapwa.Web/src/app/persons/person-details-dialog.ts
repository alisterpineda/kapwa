import { Component, afterNextRender, inject, viewChild } from '@angular/core';
import { BrnDialogRef, injectBrnDialogContext } from '@spartan-ng/brain/dialog';
import { EditService } from '../core/edit.service';
import { EditDialog, trackChanges } from '../edit/dialog-changes';
import { EditDialogShell } from '../edit/edit-dialog-shell';
import { PersonDetailsFields, PersonNotesField } from '../edit/person-form';
import { SaveState } from '../edit/save-state';

export interface PersonDetailsContext {
  personId: string;
  sex: string;
  notes: string | null;
}

/** Edits a person's sex and notes. Closes with `true` once the server has saved them. */
@Component({
  selector: 'app-person-details-dialog',
  imports: [EditDialogShell, PersonDetailsFields, PersonNotesField],
  template: `
    <app-edit-dialog-shell
      title="Edit person"
      [message]="message()"
      [saving]="saving()"
      (saved)="save($event)"
      (cancelled)="ref.close(undefined)"
    >
      <app-person-details-fields />
      <app-person-notes-field />
    </app-edit-dialog-shell>
  `,
})
export class PersonDetailsDialog implements EditDialog {
  private readonly edits = inject(EditService);
  protected readonly ref = inject<BrnDialogRef<boolean>>(BrnDialogRef);
  private readonly context = injectBrnDialogContext<PersonDetailsContext>();
  private readonly fields = viewChild.required(PersonDetailsFields);
  private readonly notes = viewChild.required(PersonNotesField);

  private readonly write = new SaveState();
  protected readonly saving = this.write.saving;
  protected readonly message = this.write.message;
  readonly changes = trackChanges(() => [this.fields().entered(), this.notes().entered()], this.write.saving);

  constructor() {
    const { sex, notes } = this.context;
    // The fields exist once the view is built.
    afterNextRender(() => {
      this.fields().set({ sex });
      this.notes().set(notes);
    });
  }

  protected save(event: Event): void {
    event.preventDefault();
    const details = { ...this.fields().value(), notes: this.notes().value() };
    this.write.run(this.edits.updatePerson(this.context.personId, details), () => this.ref.close(true));
  }
}
