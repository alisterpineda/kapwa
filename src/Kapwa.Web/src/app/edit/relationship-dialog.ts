import { Component, inject, viewChild } from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule } from '@angular/forms';
import { BrnDialogRef, injectBrnDialogContext } from '@spartan-ng/brain/dialog';
import { HlmAlert } from '@spartan-ng/helm/alert';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmDialogImports } from '@spartan-ng/helm/dialog';
import { HlmFieldImports } from '@spartan-ng/helm/field';
import { HlmNativeSelectImports } from '@spartan-ng/helm/native-select';
import { HlmTextarea } from '@spartan-ng/helm/textarea';
import { EditService } from '../core/edit.service';
import { label, relationshipTypeLabel } from '../core/labels';
import { CitationLinkView, RelationshipView } from '../core/models';
import { relatedName } from '../persons/person-lines';
import { parentChildStatuses, parentChildTypes } from '../core/vocabulary';
import { ConfirmContext, Confirmations } from './confirm-dialog';
import { CitationChooser } from './citation-chooser';
import { PersonToName } from './new-citation-dialog';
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
   * The relationship's citation links. When given, the dialog lets the citations be changed, saving them with the
   * relationship, and offers to remove the relationship.
   */
  citations?: CitationLinkView[];
  /** The two people it joins, whom its citations should name; the first is the one whose citations are suggested. */
  people?: PersonToName[];
}

/** What the dialog starts from for a relationship the page of the person given holds. */
export function relationshipContext(relationship: RelationshipView, person: PersonToName): RelationshipContext {
  return {
    relationshipId: relationship.id,
    relationshipType: relationship.relationshipType,
    status: relationship.status,
    notes: relationship.untrusted.notes,
    citations: relationship.citations,
    people: [person, { id: relationship.otherPerson.personId, name: relatedName(relationship.otherPerson) }],
  };
}

/**
 * Edits a relationship's type, status and notes and, when the context gives its citations, the citations it is cited
 * by, and removes it. Everything changed is saved together on Save, apart from what the citations box saves at once,
 * which is said through `savedWhileOpen`. Closes with `true` once the server has saved the relationship or removed it.
 */
@Component({
  selector: 'app-relationship-dialog',
  imports: [CitationChooser, ReactiveFormsModule, HlmAlert, HlmButton, HlmFieldImports, HlmNativeSelectImports, HlmTextarea, HlmDialogImports],
  host: { class: 'grid gap-6' },
  template: `
    <hlm-dialog-header>
      <h2 hlmDialogTitle>Edit relationship</h2>
    </hlm-dialog-header>
    <form hlmFieldGroup novalidate [formGroup]="form" (submit)="save($event)">
      <hlm-field>
        <label hlmFieldLabel for="relationship-type">Type</label>
        <hlm-native-select selectId="relationship-type" formControlName="relationshipType">
          @for (type of types; track type) {
            <option hlmNativeSelectOption [value]="type">{{ typeLabel(type) }}</option>
          }
        </hlm-native-select>
      </hlm-field>
      <hlm-field>
        <label hlmFieldLabel for="relationship-status">Status</label>
        <hlm-native-select selectId="relationship-status" formControlName="status">
          @for (status of statuses; track status) {
            <option hlmNativeSelectOption [value]="status">{{ label(status) }}</option>
          }
        </hlm-native-select>
      </hlm-field>
      <hlm-field>
        <label hlmFieldLabel for="relationship-notes">Notes</label>
        <textarea hlmTextarea id="relationship-notes" rows="3" formControlName="notes"></textarea>
      </hlm-field>
      @if (context.citations; as citations) {
        <app-citation-chooser [people]="context.people ?? []" [links]="citations" (wrote)="context.savedWhileOpen?.()" />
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
  private readonly confirmations = inject(Confirmations);
  protected readonly ref = inject<BrnDialogRef<boolean>>(BrnDialogRef);
  protected readonly context = injectBrnDialogContext<RelationshipContext & SavesWhileOpen>();
  private readonly chooser = viewChild(CitationChooser);

  protected readonly label = label;
  protected readonly typeLabel = relationshipTypeLabel;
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
    const chooser = this.chooser();
    this.write.run(
      this.edits.updateRelationship(this.context.relationshipId, {
        relationshipType,
        status,
        notes: textOrNull(notes),
        ...chooser?.changes(),
      }),
      () => this.ref.close(true),
    );
  }

  protected remove(): void {
    confirmRemovalIn(this.confirmations, this.ref, this.write, removeRelationshipPrompt, () =>
      this.edits.deleteRelationship(this.context.relationshipId),
    );
  }
}
