import { Component, inject } from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule } from '@angular/forms';
import { BrnDialogRef, injectBrnDialogContext } from '@spartan-ng/brain/dialog';
import { HlmAlert } from '@spartan-ng/helm/alert';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmDialogImports } from '@spartan-ng/helm/dialog';
import { HlmInput } from '@spartan-ng/helm/input';
import { HlmLabel } from '@spartan-ng/helm/label';
import { HlmNativeSelectImports } from '@spartan-ng/helm/native-select';
import { EditService } from '../core/edit.service';
import { label } from '../core/labels';
import { RelationshipView } from '../core/models';
import { parentChildStatuses, relationshipTypesFor } from '../core/vocabulary';
import { SaveState, textOrNull } from './save-state';

export interface RelationshipContext {
  relationshipId: string;
  kind: string;
  relationshipType: string;
  status: string | null;
  notes: string | null;
}

/** What the dialog starts from for a relationship the page holds. */
export function relationshipContext(relationship: RelationshipView): RelationshipContext {
  return {
    relationshipId: relationship.id,
    kind: relationship.kind,
    relationshipType: relationship.relationshipType,
    status: relationship.status,
    notes: relationship.untrusted.notes,
  };
}

/** Edits a relationship's type, and its status for a parent and child. Closes with `true` once the server has saved it. */
@Component({
  selector: 'app-relationship-dialog',
  imports: [ReactiveFormsModule, HlmAlert, HlmButton, HlmInput, HlmLabel, HlmNativeSelectImports, HlmDialogImports],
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
      @if (parentChild) {
        <div class="grid gap-2">
          <label hlmLabel for="relationship-status">Status</label>
          <hlm-native-select selectId="relationship-status" formControlName="status">
            @for (status of statuses; track status) {
              <option hlmNativeSelectOption [value]="status">{{ label(status) }}</option>
            }
          </hlm-native-select>
        </div>
      }
      <div class="grid gap-2">
        <label hlmLabel for="relationship-notes">Notes</label>
        <textarea hlmInput id="relationship-notes" rows="3" formControlName="notes"></textarea>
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
export class RelationshipDialog {
  private readonly edits = inject(EditService);
  protected readonly ref = inject<BrnDialogRef<boolean>>(BrnDialogRef);
  private readonly context = injectBrnDialogContext<RelationshipContext>();

  protected readonly label = label;
  protected readonly parentChild = this.context.kind === 'parent_child';
  protected readonly types = relationshipTypesFor(this.context.kind);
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
        status: this.parentChild ? status : null,
        notes: textOrNull(notes),
      }),
      () => this.ref.close(true),
    );
  }
}
