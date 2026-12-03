import { Component, inject, viewChild } from '@angular/core';
import { BrnDialogRef, injectBrnDialogContext } from '@spartan-ng/brain/dialog';
import { HlmAlert } from '@spartan-ng/helm/alert';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmDialogImports } from '@spartan-ng/helm/dialog';
import { EditService } from '../core/edit.service';
import { PersonPicker } from '../edit/person-picker';
import { SaveState } from '../edit/save-state';

export interface LinkNameContext {
  entryNameId: string;
}

/** Links an entry name to a person the user finds or describes. Closes with `true` once the server has saved it. */
@Component({
  selector: 'app-link-name-dialog',
  imports: [PersonPicker, HlmAlert, HlmButton, HlmDialogImports],
  host: { class: 'grid gap-6' },
  template: `
    <hlm-dialog-header>
      <h2 hlmDialogTitle>Link name to a person</h2>
    </hlm-dialog-header>
    <form class="grid gap-6" novalidate (submit)="save($event)">
      <app-person-picker />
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
export class LinkNameDialog {
  private readonly edits = inject(EditService);
  protected readonly ref = inject<BrnDialogRef<boolean>>(BrnDialogRef);
  private readonly context = injectBrnDialogContext<LinkNameContext>();
  private readonly picker = viewChild.required(PersonPicker);

  private readonly write = new SaveState();
  protected readonly saving = this.write.saving;
  protected readonly message = this.write.message;

  protected save(event: Event): void {
    event.preventDefault();
    const who = this.picker().value();
    if (!who) {
      this.message.set('Choose a person, or describe a new one with a name.');
      return;
    }
    this.write.run(this.edits.linkEntryName(this.context.entryNameId, who), () => this.ref.close(true));
  }
}
