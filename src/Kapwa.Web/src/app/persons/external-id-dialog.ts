import { Component, computed, inject, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { FormControl, FormGroup, ReactiveFormsModule } from '@angular/forms';
import { BrnDialogRef, injectBrnDialogContext } from '@spartan-ng/brain/dialog';
import { Observable, map } from 'rxjs';
import { HlmAlert } from '@spartan-ng/helm/alert';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmDialogImports } from '@spartan-ng/helm/dialog';
import { HlmFieldImports } from '@spartan-ng/helm/field';
import { HlmInput } from '@spartan-ng/helm/input';
import { HlmNativeSelectImports } from '@spartan-ng/helm/native-select';
import { EditService } from '../core/edit.service';
import { label } from '../core/labels';
import { ExternalIdView, NewExternalId } from '../core/models';
import { externalIdSystems } from '../core/vocabulary';
import { EditDialog, trackChanges } from '../edit/dialog-changes';
import { SaveState } from '../edit/save-state';
import { externalIdProblem, suggestedExternalId } from './external-ids';

export interface ExternalIdContext {
  personId: string;
  /** The external ID to edit; left out when the dialog adds one. */
  externalId?: ExternalIdView;
}

/**
 * Adds an external ID to a person, or edits one. A value that is not an ID as typed, such as a pasted link, gets a
 * suggestion the user can take, and is not sent: saving it says under the box what an ID looks like. An ID someone else
 * carries is saved, and one this person already carries is refused with the server's message. Closes with `true` once
 * the server has saved it.
 */
@Component({
  selector: 'app-external-id-dialog',
  imports: [ReactiveFormsModule, HlmAlert, HlmButton, HlmDialogImports, HlmFieldImports, HlmInput, HlmNativeSelectImports],
  host: { class: 'grid gap-6' },
  template: `
    <hlm-dialog-header>
      <h2 hlmDialogTitle>{{ context.externalId ? 'Edit external ID' : 'Add external ID' }}</h2>
    </hlm-dialog-header>
    <form hlmFieldGroup novalidate [formGroup]="form" (submit)="save($event)">
      <hlm-field>
        <label hlmFieldLabel for="external-id-system">System</label>
        <hlm-native-select selectId="external-id-system" formControlName="system">
          @for (system of systems; track system) {
            <option hlmNativeSelectOption [value]="system">{{ label(system) }}</option>
          }
        </hlm-native-select>
      </hlm-field>
      <hlm-field>
        <label hlmFieldLabel for="external-id-value">ID</label>
        <input hlmInput id="external-id-value" type="text" autocomplete="off" formControlName="value" [forceInvalid]="!!problem()" />
        @if (problem(); as text) {
          <hlm-field-error forceShow class="problem">{{ text }}</hlm-field-error>
        }
        @if (suggestion(); as id) {
          <p hlmFieldDescription class="suggestion">
            Did you mean
            <button hlmBtn type="button" variant="link" class="h-auto p-0" (click)="take(id)">{{ id }}</button>?
          </p>
        }
      </hlm-field>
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
export class ExternalIdDialog implements EditDialog {
  private readonly edits = inject(EditService);
  protected readonly ref = inject<BrnDialogRef<boolean>>(BrnDialogRef);
  protected readonly context = injectBrnDialogContext<ExternalIdContext>();

  protected readonly label = label;
  protected readonly systems = externalIdSystems;

  protected readonly form = new FormGroup({
    system: new FormControl(this.context.externalId?.system ?? externalIdSystems[0], { nonNullable: true }),
    value: new FormControl(this.context.externalId?.untrusted.value ?? '', { nonNullable: true }),
  });

  private readonly typed = toSignal(this.form.valueChanges.pipe(map(() => this.form.getRawValue())), {
    initialValue: this.form.getRawValue(),
  });

  /** The ID the user most likely means, when what they typed is not one as it stands. */
  protected readonly suggestion = computed(() => suggestedExternalId(this.typed().system, this.typed().value));

  /** Whether the user has tried to save, after which what is wrong with the ID shows, and stays current as they type. */
  private readonly tried = signal(false);

  /** What is wrong with the ID as it stands, once the user has tried to save: blank, or not shaped as its system writes IDs. */
  protected readonly problem = computed(() => {
    if (!this.tried()) {
      return null;
    }
    const { system, value } = this.typed();
    return value.trim() === '' ? 'Enter the ID.' : externalIdProblem(system, value.trim());
  });

  private readonly write = new SaveState();
  protected readonly saving = this.write.saving;
  protected readonly message = this.write.message;
  readonly changes = trackChanges(() => this.form.getRawValue(), this.write.saving);

  protected take(id: string): void {
    this.form.controls.value.setValue(id);
  }

  protected save(event: Event): void {
    event.preventDefault();
    const { system, value } = this.form.getRawValue();
    const externalId: NewExternalId = { system, value: value.trim() };
    this.tried.set(true);
    if (this.problem()) {
      return;
    }
    const id = this.context.externalId?.id;
    const request: Observable<unknown> = id
      ? this.edits.updateExternalId(id, externalId)
      : this.edits.addExternalId(this.context.personId, externalId);
    this.write.run(request, () => this.ref.close(true));
  }
}
