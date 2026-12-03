import { Component, afterNextRender, inject, viewChild } from '@angular/core';
import { BrnDialogRef, injectBrnDialogContext } from '@spartan-ng/brain/dialog';
import { HlmAlert } from '@spartan-ng/helm/alert';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmDialogImports } from '@spartan-ng/helm/dialog';
import { EditService } from '../core/edit.service';
import { PersonDetailsFields } from '../edit/person-form';
import { SaveState } from '../edit/save-state';

export interface PersonDetailsContext {
  personId: string;
  sex: string;
  livingStatus: string;
}

/** Edits a person's sex and living status. Closes with `true` once the server has saved them. */
@Component({
  selector: 'app-person-details-dialog',
  imports: [PersonDetailsFields, HlmAlert, HlmButton, HlmDialogImports],
  host: { class: 'grid gap-6' },
  template: `
    <hlm-dialog-header>
      <h2 hlmDialogTitle>Edit person</h2>
    </hlm-dialog-header>
    <form class="grid gap-6" novalidate (submit)="save($event)">
      <app-person-details-fields />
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
export class PersonDetailsDialog {
  private readonly edits = inject(EditService);
  protected readonly ref = inject<BrnDialogRef<boolean>>(BrnDialogRef);
  private readonly context = injectBrnDialogContext<PersonDetailsContext>();
  private readonly fields = viewChild.required(PersonDetailsFields);

  private readonly write = new SaveState();
  protected readonly saving = this.write.saving;
  protected readonly message = this.write.message;

  constructor() {
    const { sex, livingStatus } = this.context;
    // The fields exist once the view is built.
    afterNextRender(() => this.fields().set({ sex, livingStatus }));
  }

  protected save(event: Event): void {
    event.preventDefault();
    this.write.run(this.edits.updatePerson(this.context.personId, this.fields().value()), () => this.ref.close(true));
  }
}
