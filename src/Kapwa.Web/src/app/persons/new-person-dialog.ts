import { Component, inject, viewChild } from '@angular/core';
import { BrnDialogRef } from '@spartan-ng/brain/dialog';
import { HlmAlert } from '@spartan-ng/helm/alert';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmDialogImports } from '@spartan-ng/helm/dialog';
import { HlmFieldGroup } from '@spartan-ng/helm/field';
import { EditService } from '../core/edit.service';
import { EditDialog, trackChanges } from '../edit/dialog-changes';
import { PersonForm, PersonNotesField } from '../edit/person-form';
import { SaveState } from '../edit/save-state';

/** Creates a person, with notes on them if any are given. Closes with the person's ID once the server has saved them. */
@Component({
  selector: 'app-new-person-dialog',
  imports: [PersonForm, PersonNotesField, HlmAlert, HlmButton, HlmDialogImports, HlmFieldGroup],
  host: { class: 'grid gap-6' },
  template: `
    <hlm-dialog-header>
      <h2 hlmDialogTitle>New person</h2>
    </hlm-dialog-header>
    <form hlmFieldGroup novalidate (submit)="save($event)">
      <app-person-form />
      <app-person-notes-field />
      @if (message(); as text) {
        <div hlmAlert variant="destructive" role="alert">{{ text }}</div>
      }
      <hlm-dialog-footer>
        <button hlmBtn type="button" variant="outline" [disabled]="saving()" (click)="ref.close(undefined)">Cancel</button>
        <button hlmBtn type="submit" [disabled]="saving()">Save</button>
      </hlm-dialog-footer>
    </form>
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
