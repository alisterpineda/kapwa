import { Component, viewChild } from '@angular/core';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmInput } from '@spartan-ng/helm/input';
import { FormArray, FormControl, FormGroup, ReactiveFormsModule } from '@angular/forms';
import { HlmLabel } from '@spartan-ng/helm/label';
import { HlmNativeSelectImports } from '@spartan-ng/helm/native-select';
import { label, livingLabel, sexLabel } from '../core/labels';
import { NewPerson, NewPersonName } from '../core/models';
import { livingStatuses, namePartTypes, sexes } from '../core/vocabulary';

/**
 * The fields of a person's name: the name as written and its typed parts. It holds no Save button and sends nothing;
 * the page or dialog around it asks for `value()` when the user saves.
 */
@Component({
  selector: 'app-name-fields',
  imports: [ReactiveFormsModule, HlmButton, HlmInput, HlmLabel, HlmNativeSelectImports],
  template: `
    <div class="grid gap-6" [formGroup]="form">
      <div class="grid gap-2">
        <label hlmLabel for="person-name-as-written">Name as written</label>
        <input hlmInput id="person-name-as-written" type="text" formControlName="nameAsWritten" />
        @if (showBlankName) {
          <p class="text-destructive text-sm" role="alert">Enter the name as written.</p>
        }
      </div>

      <fieldset class="grid gap-3">
        <legend class="mb-1 text-sm font-medium">Name parts</legend>
        <div formArrayName="parts" class="grid gap-3">
          @for (part of parts.controls; track part; let i = $index) {
            <div class="flex items-center gap-2" [formGroupName]="i">
              <label class="sr-only" [for]="'person-part-type-' + i">Part type</label>
              <hlm-native-select [selectId]="'person-part-type-' + i" formControlName="type">
                @for (type of types; track type) {
                  <option hlmNativeSelectOption [value]="type">{{ label(type) }}</option>
                }
              </hlm-native-select>
              <input hlmInput class="min-w-0 flex-1" type="text" aria-label="Part value" formControlName="value" />
              <button hlmBtn type="button" variant="outline" size="sm" (click)="removePart(i)">Remove</button>
            </div>
          }
        </div>
        <div>
          <button hlmBtn type="button" variant="outline" size="sm" (click)="addPart()">Add part</button>
        </div>
      </fieldset>
    </div>
  `,
})
export class NameFields {
  protected readonly label = label;
  protected readonly types = namePartTypes;

  protected readonly parts = new FormArray<FormGroup<{ type: FormControl<string>; value: FormControl<string> }>>([]);

  protected readonly form = new FormGroup({
    nameAsWritten: new FormControl('', { nonNullable: true }),
    parts: this.parts,
  });

  /** Whether the fields have been asked for their value while the name is blank. */
  protected showBlankName = false;

  /** Fills the fields with a name that already exists. */
  set(name: { nameAsWritten: string; parts: { type: string; value: string }[] }): void {
    this.form.controls.nameAsWritten.setValue(name.nameAsWritten);
    this.parts.clear();
    for (const part of name.parts) {
      this.addPart(part);
    }
  }

  protected addPart(part?: { type: string; value: string }): void {
    this.parts.push(
      new FormGroup({
        type: new FormControl(part?.type ?? namePartTypes[0], { nonNullable: true }),
        value: new FormControl(part?.value ?? '', { nonNullable: true }),
      }),
    );
  }

  protected removePart(index: number): void {
    this.parts.removeAt(index);
  }

  /** The name the user wrote, or null while it is blank. Parts left without text are dropped. */
  value(): NewPersonName | null {
    const name = this.form.getRawValue().nameAsWritten.trim();
    this.showBlankName = name === '';
    if (name === '') {
      return null;
    }
    const nameParts = this.parts.controls
      .map((part) => ({ type: part.controls.type.value, value: part.controls.value.value.trim() }))
      .filter((part) => part.value !== '');
    return { nameAsWritten: name, ...(nameParts.length > 0 ? { nameParts } : {}) };
  }
}

/** The selects for a person's sex and living status, both starting at unknown. It sends nothing; ask it for `value()`. */
@Component({
  selector: 'app-person-details-fields',
  imports: [ReactiveFormsModule, HlmLabel, HlmNativeSelectImports],
  template: `
    <div class="grid gap-6" [formGroup]="form">
      <div class="grid gap-2">
        <label hlmLabel for="person-sex">Sex</label>
        <hlm-native-select selectId="person-sex" formControlName="sex">
          @for (sex of sexes; track sex) {
            <option hlmNativeSelectOption [value]="sex">{{ sexLabel(sex) }}</option>
          }
        </hlm-native-select>
      </div>

      <div class="grid gap-2">
        <label hlmLabel for="person-living-status">Living status</label>
        <hlm-native-select selectId="person-living-status" formControlName="livingStatus">
          @for (status of statuses; track status) {
            <option hlmNativeSelectOption [value]="status">{{ livingLabel(status) }}</option>
          }
        </hlm-native-select>
      </div>
    </div>
  `,
})
export class PersonDetailsFields {
  protected readonly sexLabel = sexLabel;
  protected readonly livingLabel = livingLabel;
  protected readonly sexes = sexes;
  protected readonly statuses = livingStatuses;

  protected readonly form = new FormGroup({
    sex: new FormControl('unknown', { nonNullable: true }),
    livingStatus: new FormControl('unknown', { nonNullable: true }),
  });

  /** Fills the selects with what a person already has. */
  set(details: { sex: string; livingStatus: string }): void {
    this.form.setValue(details);
  }

  value(): { sex: string; livingStatus: string } {
    return this.form.getRawValue();
  }
}

/**
 * The fields of a new person: the name as written, its typed parts, sex and living status. It holds no Save button
 * and sends nothing; the page around it asks for `value()` when the user saves.
 */
@Component({
  selector: 'app-person-form',
  imports: [NameFields, PersonDetailsFields],
  template: `
    <div class="grid gap-6">
      <app-name-fields />
      <app-person-details-fields />
    </div>
  `,
})
export class PersonForm {
  private readonly nameFields = viewChild.required(NameFields);
  private readonly details = viewChild.required(PersonDetailsFields);

  /** The person the user described, or null while the name is blank. Parts left without text are dropped. */
  value(): NewPerson | null {
    const name = this.nameFields().value();
    return name ? { ...name, ...this.details().value() } : null;
  }
}
