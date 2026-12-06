import { Component, inject } from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule } from '@angular/forms';
import { BrnDialogRef, injectBrnDialogContext } from '@spartan-ng/brain/dialog';
import { HlmAlert } from '@spartan-ng/helm/alert';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmDialogImports, HlmDialogService } from '@spartan-ng/helm/dialog';
import { HlmInput } from '@spartan-ng/helm/input';
import { HlmLabel } from '@spartan-ng/helm/label';
import { HlmNativeSelectImports } from '@spartan-ng/helm/native-select';
import { EditService } from '../core/edit.service';
import { label } from '../core/labels';
import { CitationLinkView, RelationshipView } from '../core/models';
import { parentChildStatuses, parentChildTypes } from '../core/vocabulary';
import { ConfirmContext } from './confirm-dialog';
import { DialogCitations } from './dialog-citations';
import { SavesWhileOpen, confirmRemovalIn } from './open-dialog';
import { SaveState, textOrNull } from './save-state';

/** What the user confirms before a relationship is removed. */
export const removeRelationshipPrompt: ConfirmContext = {
  title: 'Remove relationship',
  text: 'Remove this relationship? Its citation links are removed with it.',
  confirmLabel: 'Remove',
};

export interface RelationshipContext {
  relationshipId: string;
  relationshipType: string;
  status: string | null;
  notes: string | null;
  /**
   * The relationship's citation links. When given, the dialog lists them to be edited or removed, and offers to remove
   * the relationship.
   */
  citations?: CitationLinkView[];
}

/** What the dialog starts from for a relationship the page holds. */
export function relationshipContext(relationship: RelationshipView): RelationshipContext {
  return {
    relationshipId: relationship.id,
    relationshipType: relationship.relationshipType,
    status: relationship.status,
    notes: relationship.untrusted.notes,
    citations: relationship.citations,
  };
}

/**
 * Edits a relationship's type, status and notes and, when the context gives its citations, its citation links, and
 * removes it. Closes with `true` once the server has saved the relationship or removed it. A citation link changed in
 * it is saved while it stays open, keeping what is typed in its form, and said through `savedWhileOpen`.
 */
@Component({
  selector: 'app-relationship-dialog',
  imports: [DialogCitations, ReactiveFormsModule, HlmAlert, HlmButton, HlmInput, HlmLabel, HlmNativeSelectImports, HlmDialogImports],
  host: { class: 'grid gap-6' },
  template: `
    <hlm-dialog-header>
      <h2 hlmDialogTitle>Edit relationship</h2>
    </hlm-dialog-header>
    <form class="grid gap-6" novalidate [formGroup]="form" (submit)="save($event)">
      <div class="grid gap-2">
        <label hlmLabel for="relationship-type">Type</label>
        <hlm-native-select selectId="relationship-type" formControlName="relationshipType">
          @for (type of types; track type) {
            <option hlmNativeSelectOption [value]="type">{{ label(type) }}</option>
          }
        </hlm-native-select>
      </div>
      <div class="grid gap-2">
        <label hlmLabel for="relationship-status">Status</label>
        <hlm-native-select selectId="relationship-status" formControlName="status">
          @for (status of statuses; track status) {
            <option hlmNativeSelectOption [value]="status">{{ label(status) }}</option>
          }
        </hlm-native-select>
      </div>
      <div class="grid gap-2">
        <label hlmLabel for="relationship-notes">Notes</label>
        <textarea hlmInput id="relationship-notes" rows="3" formControlName="notes"></textarea>
      </div>
      @if (context.citations; as citations) {
        <app-dialog-citations [citations]="citations" (changed)="context.savedWhileOpen?.()" />
      }
      @if (message(); as text) {
        <div hlmAlert variant="destructive" role="alert">{{ text }}</div>
      }
      <hlm-dialog-footer>
        @if (context.citations) {
          <button hlmBtn type="button" variant="destructive" class="sm:mr-auto" [disabled]="saving()" (click)="remove()">
            Remove relationship
          </button>
        }
        <button hlmBtn type="button" variant="outline" (click)="ref.close(undefined)">Cancel</button>
        <button hlmBtn type="submit" [disabled]="saving()">Save</button>
      </hlm-dialog-footer>
    </form>
  `,
})
export class RelationshipDialog {
  private readonly edits = inject(EditService);
  private readonly dialogs = inject(HlmDialogService);
  protected readonly ref = inject<BrnDialogRef<boolean>>(BrnDialogRef);
  protected readonly context = injectBrnDialogContext<RelationshipContext & SavesWhileOpen>();

  protected readonly label = label;
  protected readonly types = parentChildTypes;
  protected readonly statuses = parentChildStatuses;

  protected readonly form = new FormGroup({
    relationshipType: new FormControl(this.context.relationshipType, { nonNullable: true }),
    status: new FormControl(this.context.status ?? parentChildStatuses[0], { nonNullable: true }),
    notes: new FormControl(this.context.notes ?? '', { nonNullable: true }),
  });

  private readonly write = new SaveState();
  protected readonly saving = this.write.saving;
  protected readonly message = this.write.message;

  protected save(event: Event): void {
    event.preventDefault();
    const { relationshipType, status, notes } = this.form.getRawValue();
    this.write.run(
      this.edits.updateRelationship(this.context.relationshipId, {
        relationshipType,
        status,
        notes: textOrNull(notes),
      }),
      () => this.ref.close(true),
    );
  }

  protected remove(): void {
    confirmRemovalIn(this.dialogs, this.ref, this.write, removeRelationshipPrompt, () =>
      this.edits.deleteRelationship(this.context.relationshipId),
    );
  }
}
