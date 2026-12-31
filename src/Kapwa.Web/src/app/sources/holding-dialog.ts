import { Component, inject, signal } from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule } from '@angular/forms';
import { BrnDialogRef, injectBrnDialogContext } from '@spartan-ng/brain/dialog';
import { HlmFieldImports } from '@spartan-ng/helm/field';
import { HlmInput } from '@spartan-ng/helm/input';
import { noRepositoryMessage } from '../citations/citation-form';
import { EditDialogShell } from '../edit/edit-dialog-shell';
import { Typeahead } from '../edit/typeahead';
import { EditService } from '../core/edit.service';
import { HoldingView, SearchHit } from '../core/models';
import { EditDialog, trackChanges } from '../edit/dialog-changes';
import { SaveState, textOrNull } from '../edit/save-state';

export interface HoldingContext {
  sourceId: string;
  /** The stored holding to change; absent when adding one. */
  holding?: HoldingView;
}

/**
 * Adds a holding to a source, or changes a stored holding's note and link. A stored holding keeps its repository: a copy
 * at another repository is another holding. Closes with `true` once the server has saved it.
 */
@Component({
  selector: 'app-holding-dialog',
  imports: [ReactiveFormsModule, EditDialogShell, Typeahead, HlmFieldImports, HlmInput],
  template: `
    <app-edit-dialog-shell
      [title]="context.holding ? 'Edit note and link' : 'Add repository'"
      [message]="message()"
      [saving]="saving()"
      (saved)="save($event)"
      (cancelled)="ref.close(undefined)"
    >
      <div class="contents" [formGroup]="form">
        @if (context.holding; as holding) {
          <hlm-field>
            <span hlmFieldTitle>Repository</span>
            <p class="holding-repository text-sm">{{ holding.untrusted.repositoryName }}</p>
          </hlm-field>
        } @else {
          <app-typeahead
            kind="repository"
            label="Repository"
            placeholder="Search repositories by name"
            extra="New repository"
            [text]="repositoryName()"
            (typed)="typed($event)"
            (picked)="picked($event)"
            (extraPicked)="added($event)"
          >
            @if (!chosen() && repositoryName().trim() !== '') {
              <hlm-field-error forceShow>{{ noRepositoryMessage }}</hlm-field-error>
            }
          </app-typeahead>
        }
        <hlm-field>
          <label hlmFieldLabel for="holding-note">Note</label>
          <input hlmInput id="holding-note" type="text" formControlName="note" placeholder="Original register, microfilm 007768845" />
        </hlm-field>
        <hlm-field>
          <label hlmFieldLabel for="holding-url">Link</label>
          <input hlmInput id="holding-url" type="text" formControlName="url" placeholder="https://" />
        </hlm-field>
      </div>
    </app-edit-dialog-shell>
  `,
})
export class HoldingDialog implements EditDialog {
  private readonly edits = inject(EditService);
  protected readonly ref = inject<BrnDialogRef<boolean>>(BrnDialogRef);
  protected readonly context = injectBrnDialogContext<HoldingContext>();
  protected readonly noRepositoryMessage = noRepositoryMessage;

  protected readonly repositoryName = signal('');
  /** Whether the name is a stored repository or one the user chose to add, rather than text still being typed. */
  protected readonly chosen = signal(false);

  protected readonly form = new FormGroup({
    note: new FormControl(this.context.holding?.untrusted.note ?? '', { nonNullable: true }),
    url: new FormControl(this.context.holding?.untrusted.url ?? '', { nonNullable: true }),
  });

  private readonly write = new SaveState();
  protected readonly saving = this.write.saving;
  protected readonly message = this.write.message;
  readonly changes = trackChanges(() => ({
    ...this.form.getRawValue(),
    // A name still being searched for is nothing picked.
    repository: this.chosen() ? this.repositoryName() : null,
  }), this.write.saving);

  protected typed(name: string): void {
    this.repositoryName.set(name);
    this.chosen.set(false);
  }

  protected picked(hit: SearchHit): void {
    this.repositoryName.set(hit.untrusted.nameAsWritten ?? '');
    this.chosen.set(true);
  }

  protected added(name: string): void {
    this.repositoryName.set(name);
    this.chosen.set(true);
  }

  protected save(event: Event): void {
    event.preventDefault();
    const { note, url } = this.form.getRawValue();
    const details = { note: textOrNull(note), url: textOrNull(url) };
    const stored = this.context.holding;
    if (stored) {
      this.write.run(this.edits.updateHolding(stored.id, details), () => this.ref.close(true));
      return;
    }
    const repositoryName = this.repositoryName().trim();
    if (repositoryName === '' || !this.chosen()) {
      this.message.set(noRepositoryMessage);
      return;
    }
    this.write.run(this.edits.addHolding(this.context.sourceId, { repositoryName, ...details }), () => this.ref.close(true));
  }
}
