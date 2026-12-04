import { Component, inject, signal } from '@angular/core';
import { BrnDialogRef, injectBrnDialogContext } from '@spartan-ng/brain/dialog';
import { HlmAlert } from '@spartan-ng/helm/alert';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmDialogImports } from '@spartan-ng/helm/dialog';
import { EditService } from '../core/edit.service';
import { UnsupportedChoice } from '../core/models';
import { SaveState } from '../edit/save-state';
import { DeletionCounts } from './citation-form';

export interface DeleteCitationContext extends DeletionCounts {
  citationId: string;
}

/** Asks whether to delete a stored citation, and what to do with what only it supports. Closes with `true` once it is deleted. */
@Component({
  selector: 'app-delete-citation-dialog',
  imports: [HlmAlert, HlmButton, HlmDialogImports],
  host: { class: 'grid gap-6' },
  template: `
    <hlm-dialog-header>
      <h2 hlmDialogTitle>Delete this citation?</h2>
      <p hlmDialogDescription>
        Its {{ context.names }} {{ context.names === 1 ? 'name' : 'names' }} and {{ context.citationLinks }}
        {{ context.citationLinks === 1 ? 'citation link goes' : 'citation links go' }} with it. The people it names stay in the tree.
      </p>
    </hlm-dialog-header>
    @if (context.onlyHere > 0) {
      <fieldset class="grid gap-2">
        <legend class="mb-1 text-sm">
          {{ context.onlyHere }} {{ context.onlyHere === 1 ? 'fact or relationship is' : 'facts and relationships are' }} cited by this citation only.
        </legend>
        <label class="flex items-center gap-2 text-sm">
          <input type="radio" name="delete-conclusions" [checked]="conclusions() === 'keep'" (change)="conclusions.set('keep')" />Keep them, uncited
        </label>
        <label class="flex items-center gap-2 text-sm">
          <input type="radio" name="delete-conclusions" [checked]="conclusions() === 'remove'" (change)="conclusions.set('remove')" />Remove them too
        </label>
      </fieldset>
    }
    @if (message(); as text) {
      <div hlmAlert variant="destructive" role="alert">{{ text }}</div>
    }
    <hlm-dialog-footer>
      <button hlmBtn type="button" variant="outline" (click)="ref.close(undefined)">Cancel</button>
      <button hlmBtn type="button" variant="destructive" [disabled]="saving()" (click)="remove()">Delete</button>
    </hlm-dialog-footer>
  `,
})
export class DeleteCitationDialog {
  private readonly edits = inject(EditService);
  protected readonly ref = inject<BrnDialogRef<boolean>>(BrnDialogRef);
  protected readonly context = injectBrnDialogContext<DeleteCitationContext>();

  protected readonly conclusions = signal<UnsupportedChoice>('keep');
  private readonly write = new SaveState();
  protected readonly saving = this.write.saving;
  protected readonly message = this.write.message;

  protected remove(): void {
    this.write.run(this.edits.deleteCitation(this.context.citationId, this.conclusions()), () => this.ref.close(true));
  }
}
