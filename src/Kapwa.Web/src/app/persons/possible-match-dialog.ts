import { Component, inject, viewChild } from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule } from '@angular/forms';
import { BrnDialogRef, injectBrnDialogContext } from '@spartan-ng/brain/dialog';
import { HlmFieldImports } from '@spartan-ng/helm/field';
import { HlmNativeSelectImports } from '@spartan-ng/helm/native-select';
import { HlmTextarea } from '@spartan-ng/helm/textarea';
import { EditService } from '../core/edit.service';
import { label } from '../core/labels';
import { PossibleMatchView } from '../core/models';
import { possibleMatchStatuses } from '../core/vocabulary';
import { EditDialog, trackChanges } from '../edit/dialog-changes';
import { EditDialogShell } from '../edit/edit-dialog-shell';
import { PersonPicker } from '../edit/person-picker';
import { SaveState, textOrNull } from '../edit/save-state';
import { relatedName } from './person-lines';

export interface PossibleMatchContext {
  /** The person whose page the dialog opens from. */
  personId: string;
  personName: string;
  /** The possible match to edit; left out to add one. */
  match?: PossibleMatchView;
}

/**
 * Records that the person may be the same as someone in the tree, or edits that: whether it is disproven, and the notes.
 * A possible match keeps its two people once saved. Closes with `true` once the server has saved it.
 */
@Component({
  selector: 'app-possible-match-dialog',
  imports: [EditDialogShell, PersonPicker, ReactiveFormsModule, HlmFieldImports, HlmNativeSelectImports, HlmTextarea],
  template: `
    <app-edit-dialog-shell
      [title]="context.match ? 'Edit possible match' : 'Add possible match'"
      [message]="message()"
      [saving]="saving()"
      (saved)="save($event)"
      (cancelled)="ref.close(undefined)"
    >
      <div class="contents" [formGroup]="form">
        @if (context.match; as match) {
          <p class="match-people text-sm">{{ context.personName }} and {{ name(match.otherPerson) }}</p>
        } @else {
          <app-person-picker [describes]="false" [except]="context.personId" />
        }
        <hlm-field>
          <label hlmFieldLabel for="possible-match-status">Status</label>
          <hlm-native-select selectId="possible-match-status" formControlName="status">
            <option hlmNativeSelectOption value="">Open</option>
            @for (status of statuses; track status) {
              <option hlmNativeSelectOption [value]="status">{{ label(status) }}</option>
            }
          </hlm-native-select>
        </hlm-field>
        <hlm-field>
          <label hlmFieldLabel for="possible-match-notes">Notes</label>
          <textarea hlmTextarea id="possible-match-notes" rows="3" formControlName="notes"></textarea>
        </hlm-field>
      </div>
    </app-edit-dialog-shell>
  `,
})
export class PossibleMatchDialog implements EditDialog {
  private readonly edits = inject(EditService);
  protected readonly ref = inject<BrnDialogRef<boolean>>(BrnDialogRef);
  protected readonly context = injectBrnDialogContext<PossibleMatchContext>();
  private readonly picker = viewChild(PersonPicker);
  protected readonly name = relatedName;
  protected readonly label = label;
  protected readonly statuses = possibleMatchStatuses;

  protected readonly form = new FormGroup({
    status: new FormControl(this.context.match?.status ?? '', { nonNullable: true }),
    notes: new FormControl(this.context.match?.untrusted.notes ?? '', { nonNullable: true }),
  });

  private readonly write = new SaveState();
  protected readonly saving = this.write.saving;
  protected readonly message = this.write.message;
  readonly changes = trackChanges(() => [this.picker()?.entered() ?? null, this.form.getRawValue()], this.write.saving);

  protected save(event: Event): void {
    event.preventDefault();
    const { status, notes } = this.form.getRawValue();
    const edit = { status: status || null, notes: textOrNull(notes) };
    if (this.context.match) {
      this.write.run(this.edits.updatePossibleMatch(this.context.match.id, edit), () => this.ref.close(true));
      return;
    }

    const other = this.picker()?.chosenPerson();
    this.message.set(other ? null : 'Choose a person in the tree.');
    if (other) {
      this.write.run(this.edits.addPossibleMatch(this.context.personId, { otherPersonId: other.id, ...edit }), () => this.ref.close(true));
    }
  }
}
