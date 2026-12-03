import { Component, inject, signal, viewChild } from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule } from '@angular/forms';
import { BrnDialogRef, injectBrnDialogContext } from '@spartan-ng/brain/dialog';
import { Observable } from 'rxjs';
import { HlmAlert } from '@spartan-ng/helm/alert';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmDialogImports } from '@spartan-ng/helm/dialog';
import { HlmInput } from '@spartan-ng/helm/input';
import { HlmLabel } from '@spartan-ng/helm/label';
import { EditService } from '../core/edit.service';
import { EntryNameView } from '../core/models';
import { PersonPicker } from '../edit/person-picker';
import { SaveState, textOrNull } from '../edit/save-state';

export interface EntryNameContext {
  citationId: string;
  /** The name to edit; left out when the dialog adds a name. */
  name?: EntryNameView;
}

/** Adds a name to an entry's list, with a person if the user picks one, or edits a name's spelling and description. */
@Component({
  selector: 'app-entry-name-dialog',
  imports: [ReactiveFormsModule, PersonPicker, HlmAlert, HlmButton, HlmInput, HlmLabel, HlmDialogImports],
  host: { class: 'grid gap-6' },
  template: `
    <hlm-dialog-header>
      <h2 hlmDialogTitle>{{ context.name ? 'Edit name' : 'Add name' }}</h2>
    </hlm-dialog-header>
    <form class="grid gap-6" novalidate [formGroup]="form" (submit)="save($event)">
      <div class="grid gap-2">
        <label hlmLabel for="entry-name-spelling">Name as written</label>
        <input hlmInput id="entry-name-spelling" type="text" formControlName="nameAsWritten" />
      </div>
      <div class="grid gap-2">
        <label hlmLabel for="entry-name-description">Description</label>
        <input hlmInput id="entry-name-description" type="text" formControlName="description" />
      </div>
      @if (!context.name) {
        @if (linking()) {
          <app-person-picker />
        } @else {
          <div>
            <button hlmBtn type="button" variant="outline" size="sm" (click)="linking.set(true)">Link to a person</button>
          </div>
        }
      }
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
export class EntryNameDialog {
  private readonly edits = inject(EditService);
  protected readonly ref = inject<BrnDialogRef<boolean>>(BrnDialogRef);
  protected readonly context = injectBrnDialogContext<EntryNameContext>();
  private readonly picker = viewChild(PersonPicker);

  protected readonly linking = signal(false);
  protected readonly form = new FormGroup({
    nameAsWritten: new FormControl(this.context.name?.untrusted.nameAsWritten ?? '', { nonNullable: true }),
    description: new FormControl(this.context.name?.untrusted.description ?? '', { nonNullable: true }),
  });

  private readonly write = new SaveState();
  protected readonly saving = this.write.saving;
  protected readonly message = this.write.message;

  protected save(event: Event): void {
    event.preventDefault();
    const form = this.form.getRawValue();
    const nameAsWritten = textOrNull(form.nameAsWritten);
    if (nameAsWritten === null) {
      this.message.set('Enter the name as written.');
      return;
    }
    const name = { nameAsWritten, description: textOrNull(form.description) };
    let request: Observable<unknown>;
    if (this.context.name) {
      request = this.edits.updateEntryName(this.context.name.id, name);
    } else {
      const picker = this.picker();
      const who = picker?.value() ?? null;
      if (picker && !who) {
        this.message.set('Choose a person, or describe a new one with a name, or leave the name unlinked.');
        return;
      }
      request = this.edits.addEntryName(this.context.citationId, { ...name, ...who });
    }
    this.write.run(request, () => this.ref.close(true));
  }
}
