import { Component, inject, viewChild } from '@angular/core';
import { BrnDialogRef } from '@spartan-ng/brain/dialog';
import { EditService } from '../core/edit.service';
import { EditDialog, trackChanges } from '../edit/dialog-changes';
import { EditDialogShell } from '../edit/edit-dialog-shell';
import { PersonForm, PersonNotesField } from '../edit/person-form';
import { SaveState } from '../edit/save-state';

/** Creates a person, with notes on them if any are given. Closes with the person's ID once the server has saved them. */
@Component({
  selector: 'app-new-person-dialog',
  imports: [EditDialogShell, PersonForm, PersonNotesField],
  template: `
    <app-edit-dialog-shell
      title="New person"
      [message]="message()"
      [saving]="saving()"
      (saved)="save($event)"
      (cancelled)="ref.close(undefined)"
    >
      <app-person-form />
      <app-person-notes-field />
    </app-edit-dialog-shell>
  `,
})
export class NewPersonDialog implements EditDialog {
  private readonly edits = inject(EditService);
  protected readonly ref = inject<BrnDialogRef<string>>(BrnDialogRef);
  private readonly form = viewChild.required(PersonForm);
  private readonly notesField = viewChild.required(PersonNotesField);

  private readonly write = new SaveState();
  protected readonly saving = this.write.saving;
  protected readonly message = this.write.message;
  readonly changes = trackChanges(() => [this.form().entered(), this.notesField().entered()], this.write.saving);

  protected save(event: Event): void {
    event.preventDefault();
    const person = this.form().value();
    if (!person) {
      return;
    }
    const notes = this.notesField().value();
    this.write.run(this.edits.createPerson({ ...person, ...(notes ? { notes } : {}) }), ({ id }) => this.ref.close(id));
  }
}
