import { Component, inject } from '@angular/core';
import { BrnDialogRef, injectBrnDialogContext } from '@spartan-ng/brain/dialog';
import { HlmAlert } from '@spartan-ng/helm/alert';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmDialogImports } from '@spartan-ng/helm/dialog';
import { EditService } from '../core/edit.service';
import { SaveState } from '../edit/save-state';

export interface DeletePlaceContext {
  placeId: string;
}

/** Asks whether to delete a place with no facts and no places in it. Closes with `true` once it is deleted. */
@Component({
  selector: 'app-delete-place-dialog',
  imports: [HlmAlert, HlmButton, HlmDialogImports],
  host: { class: 'grid gap-6' },
  template: `
    <hlm-dialog-header>
      <h2 hlmDialogTitle>Delete this place?</h2>
      <p hlmDialogDescription>Nothing is in it.</p>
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
export class DeletePlaceDialog {
  private readonly edits = inject(EditService);
  protected readonly ref = inject<BrnDialogRef<boolean>>(BrnDialogRef);
  protected readonly context = injectBrnDialogContext<DeletePlaceContext>();

  private readonly write = new SaveState();
  protected readonly saving = this.write.saving;
  protected readonly message = this.write.message;

  protected remove(): void {
    this.write.run(this.edits.deletePlace(this.context.placeId), () => this.ref.close(true));
  }
}
