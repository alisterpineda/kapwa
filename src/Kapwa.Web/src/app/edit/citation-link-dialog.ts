import { Component, inject } from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule } from '@angular/forms';
import { BrnDialogRef, injectBrnDialogContext } from '@spartan-ng/brain/dialog';
import { HlmAlert } from '@spartan-ng/helm/alert';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmDialogImports } from '@spartan-ng/helm/dialog';
import { HlmInput } from '@spartan-ng/helm/input';
import { HlmLabel } from '@spartan-ng/helm/label';
import { EditService } from '../core/edit.service';
import { SaveState, textOrNull } from './save-state';

/** The words a citation link quotes and its note. */
export interface CitationLinkText {
  quote: string | null;
  note: string | null;
}

export interface CitationLinkContext extends CitationLinkText {
  linkId: string;
}

/** Edits the words a citation link quotes and its note. Closes with what it saved once the server has saved it. */
@Component({
  selector: 'app-citation-link-dialog',
  imports: [ReactiveFormsModule, HlmAlert, HlmButton, HlmInput, HlmLabel, HlmDialogImports],
  host: { class: 'grid gap-6' },
  template: `
    <hlm-dialog-header>
      <h2 hlmDialogTitle>Edit citation link</h2>
    </hlm-dialog-header>
    <form class="grid gap-6" novalidate [formGroup]="form" (submit)="save($event)">
      <div class="grid gap-2">
        <label hlmLabel for="citation-link-quote">Quoted words</label>
        <input hlmInput id="citation-link-quote" type="text" formControlName="quote" />
      </div>
      <div class="grid gap-2">
        <label hlmLabel for="citation-link-note">Note</label>
        <input hlmInput id="citation-link-note" type="text" formControlName="note" />
      </div>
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
export class CitationLinkDialog {
  private readonly edits = inject(EditService);
  protected readonly ref = inject<BrnDialogRef<CitationLinkText>>(BrnDialogRef);
  private readonly context = injectBrnDialogContext<CitationLinkContext>();

  protected readonly form = new FormGroup({
    quote: new FormControl(this.context.quote ?? '', { nonNullable: true }),
    note: new FormControl(this.context.note ?? '', { nonNullable: true }),
  });

  private readonly write = new SaveState();
  protected readonly saving = this.write.saving;
  protected readonly message = this.write.message;

  protected save(event: Event): void {
    event.preventDefault();
    const form = this.form.getRawValue();
    const text: CitationLinkText = { quote: textOrNull(form.quote), note: textOrNull(form.note) };
    this.write.run(this.edits.updateCitationLink(this.context.linkId, text), () => this.ref.close(text));
  }
}
