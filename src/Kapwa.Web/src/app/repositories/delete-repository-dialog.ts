import { Component, inject } from '@angular/core';
import { BrnDialogRef, injectBrnDialogContext } from '@spartan-ng/brain/dialog';
import { HlmAlert } from '@spartan-ng/helm/alert';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmDialogImports } from '@spartan-ng/helm/dialog';
import { EditService } from '../core/edit.service';
import { SaveState } from '../edit/save-state';

export interface DeleteRepositoryContext {
  repositoryId: string;
}

/** Asks whether to delete a repository no source lists. Closes with `true` once it is deleted. */
@Component({
  selector: 'app-delete-repository-dialog',
  imports: [HlmAlert, HlmButton, HlmDialogImports],
  host: { class: 'grid gap-6' },
  template: `
    <hlm-dialog-header>
      <h2 hlmDialogTitle>Delete this repository?</h2>
      <p hlmDialogDescription>No source lists it.</p>
    </hlm-dialog-header>
    @if (message(); as text) {
      <div hlmAlert variant="destructive" role="alert">{{ text }}</div>
    }
    <hlm-dialog-footer>
      <button hlmBtn type="button" variant="outline" (click)="ref.close(undefined)">Cancel</button>
      <button hlmBtn type="button" variant="destructive" [disabled]="saving()" (click)="remove()">Delete</button>
    </hlm-dialog-footer>
  `,
})
export class DeleteRepositoryDialog {
  private readonly edits = inject(EditService);
  protected readonly ref = inject<BrnDialogRef<boolean>>(BrnDialogRef);
  protected readonly context = injectBrnDialogContext<DeleteRepositoryContext>();

  private readonly write = new SaveState();
  protected readonly saving = this.write.saving;
  protected readonly message = this.write.message;

  protected remove(): void {
    this.write.run(this.edits.deleteRepository(this.context.repositoryId), () => this.ref.close(true));
  }
}
