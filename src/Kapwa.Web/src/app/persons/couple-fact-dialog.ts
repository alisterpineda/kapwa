import { Component, inject, viewChild } from '@angular/core';
import { ReactiveFormsModule } from '@angular/forms';
import { BrnDialogRef, injectBrnDialogContext } from '@spartan-ng/brain/dialog';
import { HlmAlert } from '@spartan-ng/helm/alert';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmDialogImports } from '@spartan-ng/helm/dialog';
import { HlmFieldImports } from '@spartan-ng/helm/field';
import { switchMap } from 'rxjs';
import { EditService } from '../core/edit.service';
import { label } from '../core/labels';
import { factBoxes, factTypeDefinitions } from '../core/vocabulary';
import { EditDialog, trackChanges } from '../edit/dialog-changes';
import { FactFields, factFieldsForm } from '../edit/fact-fields';
import { SaveState } from '../edit/save-state';

/** The fact types a couple's line adds: every one about a pair except the partnership, which Add spouse or partner records. */
export const coupleFactTypes: readonly string[] = factTypeDefinitions
  .filter((definition) => definition.people === 'pair' && definition.type !== 'partnership')
  .map((definition) => definition.type);

export interface CoupleFactContext {
  /** The person whose page it is. */
  personId: string;
  /** The couple's other person. */
  otherPersonId: string;
  /** What the two are called in the dialog's title. */
  names: string;
  /** The type of fact being added. */
  type: string;
}

/** Adds a marriage, engagement, separation or other fact of a couple, with both people in its role. Closes with `true` once the server has saved it. */
@Component({
  selector: 'app-couple-fact-dialog',
  imports: [FactFields, ReactiveFormsModule, HlmAlert, HlmButton, HlmFieldImports, HlmDialogImports],
  host: { class: 'grid gap-6' },
  template: `
    <hlm-dialog-header>
      <h2 hlmDialogTitle>Add {{ typeLabel }} for {{ context.names }}</h2>
    </hlm-dialog-header>
    <form hlmFieldGroup novalidate [formGroup]="form" (submit)="save($event)">
      <app-fact-fields [form]="form" [type]="context.type" [boxes]="boxes" />
      @if (message(); as text) {
        <div hlmAlert variant="destructive" role="alert">{{ text }}</div>
      }
      <hlm-dialog-footer>
        <button hlmBtn type="button" variant="outline" [disabled]="saving()" (click)="ref.close(undefined)">Cancel</button>
        <button hlmBtn type="submit" [disabled]="saving()">Save</button>
      </hlm-dialog-footer>
    </form>
  `,
})
export class CoupleFactDialog implements EditDialog {
  private readonly edits = inject(EditService);
  protected readonly ref = inject<BrnDialogRef<boolean>>(BrnDialogRef);
  protected readonly context = injectBrnDialogContext<CoupleFactContext>();
  private readonly fields = viewChild.required(FactFields);

  protected readonly typeLabel = label(this.context.type).toLowerCase();
  protected readonly boxes = factBoxes(this.context.type);
  protected readonly form = factFieldsForm();

  private readonly write = new SaveState();
  protected readonly saving = this.write.saving;
  protected readonly message = this.write.message;
  readonly changes = trackChanges(() => this.fields().entered(), this.write.saving);

  protected save(event: Event): void {
    event.preventDefault();
    const fact = this.fields().newFact(this.context.type);
    if (!fact) {
      return;
    }
    this.write.run(
      fact.pipe(switchMap((f) => this.edits.addPersonFact(this.context.personId, { ...f, otherPersonId: this.context.otherPersonId }))),
      () => this.ref.close(true),
    );
  }
}
