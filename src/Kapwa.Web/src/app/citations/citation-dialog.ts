import { Component, afterNextRender, inject, viewChild } from '@angular/core';
import { BrnDialogRef, injectBrnDialogContext } from '@spartan-ng/brain/dialog';
import { HlmAlert } from '@spartan-ng/helm/alert';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmDialogImports } from '@spartan-ng/helm/dialog';
import { EditService } from '../core/edit.service';
import { CitationView } from '../core/models';
import { CitationFields } from '../edit/citation-fields';
import { SaveState } from '../edit/save-state';

export interface CitationContext {
  citation: CitationView;
}

/** Edits an entry's locator fields and notes. Closes with `true` once the server has saved them. */
@Component({
  selector: 'app-citation-dialog',
  imports: [CitationFields, HlmAlert, HlmButton, HlmDialogImports],
  host: { class: 'grid gap-6' },
  template: `
    <hlm-dialog-header>
      <h2 hlmDialogTitle>Edit entry</h2>
    </hlm-dialog-header>
    <form class="grid gap-6" novalidate (submit)="save($event)">
      <app-citation-fields [recordIdField]="false" />
      @if (message(); as text) {
        <div hlmAlert variant="destructive" role="alert">{{ text }}</div>
      }
      <hlm-dialog-footer>
        <button hlmBtn type="button" variant="outline" (click)="ref.close(undefined)">Cancel</button>
        <button hlmBtn type="submit" [disabled]="saving()">Save</button>
      </hlm-dialog-footer>
    </form>
  `,
})
export class CitationDialog {
  private readonly edits = inject(EditService);
  protected readonly ref = inject<BrnDialogRef<boolean>>(BrnDialogRef);
  private readonly context = injectBrnDialogContext<CitationContext>();
  private readonly fields = viewChild.required(CitationFields);

  private readonly write = new SaveState();
  protected readonly saving = this.write.saving;
  protected readonly message = this.write.message;

  constructor() {
    // The fields exist once the view is built.
    afterNextRender(() => this.fields().fill(this.context.citation));
  }

  protected save(event: Event): void {
    event.preventDefault();
    // The server replaces every locator field, so a box the user cleared is left out and so is cleared.
    const { externalId: _unused, ...fields } = this.fields().value();
    this.write.run(this.edits.updateCitation(this.context.citation.id, fields), () => this.ref.close(true));
  }
}
