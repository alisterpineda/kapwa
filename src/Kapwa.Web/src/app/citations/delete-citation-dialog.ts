import { Component, inject, signal } from '@angular/core';
import { BrnDialogRef, injectBrnDialogContext } from '@spartan-ng/brain/dialog';
import { HlmAlertImports } from '@spartan-ng/helm/alert';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmDialogImports } from '@spartan-ng/helm/dialog';
import { EditService } from '../core/edit.service';
import { UnsupportedChoice } from '../core/models';
import { EditDialog, trackChanges } from '../edit/dialog-changes';
import { SaveState } from '../edit/save-state';
import { DeletionCounts } from './citation-form';
import { HlmFieldImports } from '@spartan-ng/helm/field';
import { HlmRadioGroupImports } from '@spartan-ng/helm/radio-group';

export interface DeleteCitationContext extends DeletionCounts {
  citationId: string;
}

/** Asks whether to delete a stored citation, and what to do with what only it supports. Closes with `true` once it is deleted. */
@Component({
  selector: 'app-delete-citation-dialog',
  imports: [HlmRadioGroupImports, HlmFieldImports, HlmAlertImports, HlmButton, HlmDialogImports],
  host: { class: 'grid gap-6' },
  template: `
    <hlm-dialog-header>
      <h2 hlmDialogTitle>Delete this citation?</h2>
      <p hlmDialogDescription>
        Its {{ context.names }} {{ context.names === 1 ? 'name' : 'names' }} and {{ context.citationLinks }}
        {{ context.citationLinks === 1 ? 'citation link goes' : 'citation links go' }} with it. The people it names stay in the tree.
      </p>
    </hlm-dialog-header>
    @if (onlyHere() > 0) {
      <fieldset hlmFieldSet>
        <legend hlmFieldLegend variant="label">{{ onlyHereText() }} cited by this citation only.</legend>
        <hlm-radio-group name="delete-cited" [value]="cited()" (valueChange)="cited.set($any($event))">
          <hlm-field orientation="horizontal">
            <hlm-radio value="keep" inputId="delete-cited-keep"><hlm-radio-indicator indicator /></hlm-radio>
            <label hlmFieldLabel class="font-normal" for="delete-cited-keep">Keep them, uncited</label>
          </hlm-field>
          <hlm-field orientation="horizontal">
            <hlm-radio value="remove" inputId="delete-cited-remove"><hlm-radio-indicator indicator /></hlm-radio>
            <label hlmFieldLabel class="font-normal" for="delete-cited-remove">Remove them too</label>
          </hlm-field>
        </hlm-radio-group>
      </fieldset>
    }
    @if (message(); as text) {
      <div hlmAlert variant="destructive"><p hlmAlertDescription>{{ text }}</p></div>
    }
    <hlm-dialog-footer>
      <button hlmBtn type="button" variant="outline" [disabled]="saving()" (click)="ref.close(undefined)">Cancel</button>
      <button hlmBtn type="button" variant="destructive" [disabled]="saving()" (click)="remove()">Delete</button>
    </hlm-dialog-footer>
  `,
})
export class DeleteCitationDialog implements EditDialog {
  private readonly edits = inject(EditService);
  protected readonly ref = inject<BrnDialogRef<boolean>>(BrnDialogRef);
  protected readonly context = injectBrnDialogContext<DeleteCitationContext>();

  /** The facts, relationships and associations that go with the citation when the user removes them too. */
  protected readonly onlyHere = () => this.context.onlyHere + this.context.associationsOnlyHere;

  protected readonly onlyHereText = (): string => {
    const count = this.onlyHere();
    if (this.context.associationsOnlyHere === 0) {
      return `${count} ${count === 1 ? 'fact or relationship is' : 'facts and relationships are'}`;
    }
    return `${count} ${count === 1 ? 'fact, relationship or association is' : 'facts, relationships and associations are'}`;
  };

  protected readonly cited = signal<UnsupportedChoice>('keep');
  private readonly write = new SaveState();
  protected readonly saving = this.write.saving;
  protected readonly message = this.write.message;
  /** A deletion holds nothing typed, so it is never asked about. */
  readonly changes = trackChanges(() => null, this.write.saving);

  protected remove(): void {
    this.write.run(this.edits.deleteCitation(this.context.citationId, this.cited()), () => this.ref.close(true));
  }
}
