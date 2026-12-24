import { Component, afterNextRender, inject, viewChild } from '@angular/core';
import { BrnDialogRef, injectBrnDialogContext } from '@spartan-ng/brain/dialog';
import { Observable } from 'rxjs';
import { HlmAlert } from '@spartan-ng/helm/alert';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmDialogImports } from '@spartan-ng/helm/dialog';
import { HlmFieldGroup } from '@spartan-ng/helm/field';
import { EditService } from '../core/edit.service';
import { NameView } from '../core/models';
import { EditDialog, trackChanges } from '../edit/dialog-changes';
import { NameFields } from '../edit/person-form';
import { SaveState } from '../edit/save-state';

export interface PersonNameContext {
  personId: string;
  /** The name to edit; left out when the dialog adds a name. */
  name?: NameView;
}

/** Adds a name to a person, or edits one. Closes with `true` once the server has saved it. */
@Component({
  selector: 'app-person-name-dialog',
  imports: [NameFields, HlmAlert, HlmButton, HlmDialogImports, HlmFieldGroup],
  host: { class: 'grid gap-6' },
  template: `
    <hlm-dialog-header>
      <h2 hlmDialogTitle>{{ context.name ? 'Edit name' : 'Add name' }}</h2>
    </hlm-dialog-header>
    <form hlmFieldGroup novalidate (submit)="save($event)">
      <app-name-fields typed />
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
export class PersonNameDialog implements EditDialog {
  private readonly edits = inject(EditService);
  protected readonly ref = inject<BrnDialogRef<boolean>>(BrnDialogRef);
  protected readonly context = injectBrnDialogContext<PersonNameContext>();
  private readonly fields = viewChild.required(NameFields);

  private readonly write = new SaveState();
  protected readonly saving = this.write.saving;
  protected readonly message = this.write.message;
  readonly changes = trackChanges(() => this.fields().entered(), this.write.saving);

  constructor() {
    const name = this.context.name;
    if (name) {
      // The fields exist once the view is built.
      afterNextRender(() =>
        this.fields().set({
          nameAsWritten: name.untrusted.nameAsWritten ?? '',
          type: name.type,
          parts: name.parts.map((part) => ({ type: part.type, value: part.untrusted.value })),
        }),
      );
    }
  }

  protected save(event: Event): void {
    event.preventDefault();
    const name = this.fields().value();
    if (!name) {
      return;
    }
    const request: Observable<unknown> = this.context.name
      ? this.edits.updatePersonName(this.context.name.id, name)
      : this.edits.addPersonName(this.context.personId, name);
    this.write.run(request, () => this.ref.close(true));
  }
}
