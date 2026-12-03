import { Component, inject } from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule } from '@angular/forms';
import { BrnDialogRef, injectBrnDialogContext } from '@spartan-ng/brain/dialog';
import { HlmAlert } from '@spartan-ng/helm/alert';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmDialogImports } from '@spartan-ng/helm/dialog';
import { HlmInput } from '@spartan-ng/helm/input';
import { HlmLabel } from '@spartan-ng/helm/label';
import { EditService } from '../core/edit.service';
import { SourceDetails } from '../core/models';
import { SaveState, textOrNull } from '../edit/save-state';

export interface SourceContext extends SourceDetails {
  sourceId: string;
}

/** Edits a source's title and notes. Closes with `true` once the server has saved them. */
@Component({
  selector: 'app-source-dialog',
  imports: [ReactiveFormsModule, HlmAlert, HlmButton, HlmInput, HlmLabel, HlmDialogImports],
  host: { class: 'grid gap-6' },
  template: `
    <hlm-dialog-header>
      <h2 hlmDialogTitle>Edit source</h2>
    </hlm-dialog-header>
    <form class="grid gap-6" novalidate [formGroup]="form" (submit)="save($event)">
      <div class="grid gap-2">
        <label hlmLabel for="source-title">Title</label>
        <input hlmInput id="source-title" type="text" formControlName="title" />
      </div>
      <div class="grid gap-2">
        <label hlmLabel for="source-notes">Notes</label>
        <textarea hlmInput id="source-notes" rows="3" formControlName="notes"></textarea>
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
export class SourceDialog {
  private readonly edits = inject(EditService);
  protected readonly ref = inject<BrnDialogRef<boolean>>(BrnDialogRef);
  private readonly context = injectBrnDialogContext<SourceContext>();

  protected readonly form = new FormGroup({
    title: new FormControl(this.context.title, { nonNullable: true }),
    notes: new FormControl(this.context.notes ?? '', { nonNullable: true }),
  });

  private readonly write = new SaveState();
  protected readonly saving = this.write.saving;
  protected readonly message = this.write.message;

  protected save(event: Event): void {
    event.preventDefault();
    const { title, notes } = this.form.getRawValue();
    const text = textOrNull(title);
    if (text === null) {
      this.message.set('Enter a title.');
      return;
    }
    this.write.run(this.edits.updateSource(this.context.sourceId, { title: text, notes: textOrNull(notes) }), () => this.ref.close(true));
  }
}
