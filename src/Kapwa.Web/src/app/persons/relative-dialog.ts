import { Component, inject, viewChild } from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule } from '@angular/forms';
import { BrnDialogRef, injectBrnDialogContext } from '@spartan-ng/brain/dialog';
import { HlmAlert } from '@spartan-ng/helm/alert';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmDialogImports } from '@spartan-ng/helm/dialog';
import { HlmLabel } from '@spartan-ng/helm/label';
import { HlmNativeSelectImports } from '@spartan-ng/helm/native-select';
import { EditService } from '../core/edit.service';
import { label } from '../core/labels';
import { NewRelative } from '../core/models';
import { parentChildStatuses, parentChildTypes } from '../core/vocabulary';
import { PersonPicker } from '../edit/person-picker';
import { SaveState } from '../edit/save-state';

export interface RelativeContext {
  personId: string;
  relation: NewRelative['relation'];
}

/** Adds a parent, spouse or child to a person, unsourced. Closes with `true` once the server has saved it. */
@Component({
  selector: 'app-relative-dialog',
  imports: [PersonPicker, ReactiveFormsModule, HlmAlert, HlmButton, HlmLabel, HlmNativeSelectImports, HlmDialogImports],
  host: { class: 'grid gap-6' },
  template: `
    <hlm-dialog-header>
      <h2 hlmDialogTitle>Add {{ context.relation }}</h2>
    </hlm-dialog-header>
    <form class="grid gap-6" novalidate [formGroup]="form" (submit)="save($event)">
      <app-person-picker />
      @if (context.relation !== 'spouse') {
        <div class="grid gap-2">
          <label hlmLabel for="relative-type">Type</label>
          <hlm-native-select selectId="relative-type" formControlName="relationshipType">
            @for (type of types; track type) {
              <option hlmNativeSelectOption [value]="type">{{ label(type) }}</option>
            }
          </hlm-native-select>
        </div>
        <div class="grid gap-2">
          <label hlmLabel for="relative-status">Status</label>
          <hlm-native-select selectId="relative-status" formControlName="status">
            @for (status of statuses; track status) {
              <option hlmNativeSelectOption [value]="status">{{ label(status) }}</option>
            }
          </hlm-native-select>
        </div>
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
export class RelativeDialog {
  private readonly edits = inject(EditService);
  protected readonly ref = inject<BrnDialogRef<boolean>>(BrnDialogRef);
  protected readonly context = injectBrnDialogContext<RelativeContext>();
  private readonly picker = viewChild.required(PersonPicker);

  protected readonly label = label;
  protected readonly types = parentChildTypes;
  protected readonly statuses = parentChildStatuses;

  protected readonly form = new FormGroup({
    relationshipType: new FormControl('birth', { nonNullable: true }),
    status: new FormControl('proven', { nonNullable: true }),
  });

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
    const relative: NewRelative = {
      relation: this.context.relation,
      ...who,
      ...(this.context.relation === 'spouse' ? {} : this.form.getRawValue()),
    };
    this.write.run(this.edits.addRelative(this.context.personId, relative), () => this.ref.close(true));
  }
}
