import { Component, inject, signal } from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule } from '@angular/forms';
import { BrnDialogRef, injectBrnDialogContext } from '@spartan-ng/brain/dialog';
import { HlmFieldImports } from '@spartan-ng/helm/field';
import { HlmInput } from '@spartan-ng/helm/input';
import { HlmTextarea } from '@spartan-ng/helm/textarea';
import { EditService } from '../core/edit.service';
import { RepositoryDetails } from '../core/models';
import { EditDialog, trackChanges } from '../edit/dialog-changes';
import { EditDialogShell } from '../edit/edit-dialog-shell';
import { SaveState, textOrNull } from '../edit/save-state';

/** The repository being edited, or nothing for a new one. */
export interface RepositoryContext {
  repository?: { id: string; name: string; notes: string | null; url: string | null };
}

/**
 * Creates a repository, or renames one and edits its link and notes. Closes with the repository's ID once the server
 * has saved it, which is the new repository's ID for a new one.
 */
@Component({
  selector: 'app-repository-dialog',
  imports: [ReactiveFormsModule, EditDialogShell, HlmFieldImports, HlmInput, HlmTextarea],
  template: `
    <app-edit-dialog-shell
      [title]="context.repository ? 'Edit repository' : 'New repository'"
      [message]="message()"
      [saving]="saving()"
      (saved)="save($event)"
      (cancelled)="ref.close(undefined)"
    >
      <div class="contents" [formGroup]="form">
        <hlm-field>
          <label hlmFieldLabel for="repository-name">Name</label>
          <input hlmInput id="repository-name" type="text" formControlName="name" [forceInvalid]="showBlankName()" />
          @if (showBlankName()) {
            <hlm-field-error forceShow>Enter a name.</hlm-field-error>
          }
        </hlm-field>
        <hlm-field>
          <label hlmFieldLabel for="repository-url">Link</label>
          <input hlmInput id="repository-url" type="text" formControlName="url" />
        </hlm-field>
        <hlm-field>
          <label hlmFieldLabel for="repository-notes">Notes</label>
          <textarea hlmTextarea id="repository-notes" rows="3" formControlName="notes"></textarea>
        </hlm-field>
      </div>
    </app-edit-dialog-shell>
  `,
})
export class RepositoryDialog implements EditDialog {
  private readonly edits = inject(EditService);
  protected readonly ref = inject<BrnDialogRef<string>>(BrnDialogRef);
  protected readonly context = injectBrnDialogContext<RepositoryContext>();

  protected readonly form = new FormGroup({
    name: new FormControl(this.context.repository?.name ?? '', { nonNullable: true }),
    url: new FormControl(this.context.repository?.url ?? '', { nonNullable: true }),
    notes: new FormControl(this.context.repository?.notes ?? '', { nonNullable: true }),
  });

  /** Whether Save was pressed while the name is blank. */
  protected readonly showBlankName = signal(false);

  private readonly write = new SaveState();
  protected readonly saving = this.write.saving;
  protected readonly message = this.write.message;
  readonly changes = trackChanges(() => this.form.getRawValue(), this.write.saving);

  protected save(event: Event): void {
    event.preventDefault();
    const { name: typed, url, notes } = this.form.getRawValue();
    const name = textOrNull(typed);
    this.showBlankName.set(name === null);
    if (name === null) {
      return;
    }
    const details: RepositoryDetails = { name, notes: textOrNull(notes), url: textOrNull(url) };
    const repository = this.context.repository;
    if (repository) {
      this.write.run(this.edits.updateRepository(repository.id, details), () => this.ref.close(repository.id));
    } else {
      this.write.run(this.edits.createRepository(details), ({ id }) => this.ref.close(id));
    }
  }
}
