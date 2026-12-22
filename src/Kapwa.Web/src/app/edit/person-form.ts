import { Component, signal, viewChild } from '@angular/core';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucidePlus } from '@ng-icons/lucide';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmFieldImports } from '@spartan-ng/helm/field';
import { HlmInput } from '@spartan-ng/helm/input';
import { FormArray, FormControl, FormGroup, ReactiveFormsModule } from '@angular/forms';
import { HlmNativeSelectImports } from '@spartan-ng/helm/native-select';
import { HlmTextarea } from '@spartan-ng/helm/textarea';
import { label, sexLabel } from '../core/labels';
import { NewPerson, NewPersonName } from '../core/models';
import { namePartTypes, sexes } from '../core/vocabulary';
import { textOrNull } from './save-state';

/**
 * The fields of a person's name: the name as written and its typed parts. It holds no Save button and sends nothing;
 * the page or dialog around it asks for `value()` when the user saves.
 */
@Component({
  selector: 'app-name-fields',
  imports: [ReactiveFormsModule, NgIcon, HlmButton, HlmFieldImports, HlmInput, HlmNativeSelectImports],
  providers: [provideIcons({ lucidePlus })],
  template: `
    <div hlmFieldGroup [formGroup]="form">
      <hlm-field>
        <label hlmFieldLabel for="person-name-as-written">Name as written</label>
        <input hlmInput id="person-name-as-written" type="text" formControlName="nameAsWritten" [forceInvalid]="showBlankName()" />
        @if (showBlankName()) {
          <hlm-field-error forceShow>Enter the name as written.</hlm-field-error>
        }
      </hlm-field>

      <div class="grid gap-3" role="group" aria-labelledby="person-name-parts-label">
        <div class="flex items-center justify-between gap-2">
          <span hlmFieldTitle id="person-name-parts-label">Name parts</span>
          <button hlmBtn type="button" variant="ghost" size="xs" class="text-muted-foreground hover:text-foreground gap-1" (click)="addPart()">
            <ng-icon name="lucidePlus" class="text-xs" aria-hidden="true" />
            <span>Add part</span>
          </button>
        </div>
        @if (parts.controls.length > 0) {
          <div formArrayName="parts" class="grid gap-2">
            @for (part of parts.controls; track part; let i = $index) {
              <div class="flex items-center gap-2" [formGroupName]="i">
                <label class="sr-only" [for]="'person-part-type-' + i">Part type</label>
                <hlm-native-select class="w-40 shrink-0" [selectId]="'person-part-type-' + i" formControlName="type">
                  @for (type of types; track type) {
                    <option hlmNativeSelectOption [value]="type">{{ label(type) }}</option>
                  }
                </hlm-native-select>
                <input hlmInput class="min-w-0 flex-1" type="text" aria-label="Part value" formControlName="value" />
                <button hlmBtn type="button" variant="ghost" size="sm" class="text-muted-foreground hover:text-destructive shrink-0" aria-label="Remove part" (click)="removePart(i)">Remove</button>
              </div>
            }
          </div>
        }
      </div>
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
  protected readonly showBlankName = signal(false);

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
    this.showBlankName.set(name === '');
    if (name === '') {
      return null;
    }
    const nameParts = this.parts.controls
      .map((part) => ({ type: part.controls.type.value, value: part.controls.value.value.trim() }))
      .filter((part) => part.value !== '');
    return { nameAsWritten: name, ...(nameParts.length > 0 ? { nameParts } : {}) };
  }
}

/** The select for a person's sex, starting at unknown. It sends nothing; ask it for `value()`. */
@Component({
  selector: 'app-person-details-fields',
  imports: [ReactiveFormsModule, HlmFieldImports, HlmNativeSelectImports],
  template: `
    <div hlmFieldGroup [formGroup]="form">
      <hlm-field>
        <label hlmFieldLabel for="person-sex">Sex</label>
        <hlm-native-select selectId="person-sex" formControlName="sex">
          @for (sex of sexes; track sex) {
            <option hlmNativeSelectOption [value]="sex">{{ sexLabel(sex) }}</option>
          }
        </hlm-native-select>
      </hlm-field>
    </div>
  `,
})
export class PersonDetailsFields {
  protected readonly sexLabel = sexLabel;
  protected readonly sexes = sexes;

  protected readonly form = new FormGroup({
    sex: new FormControl('unknown', { nonNullable: true }),
  });

  /** Fills the selects with what a person already has. */
  set(details: { sex: string }): void {
    this.form.setValue(details);
  }

  value(): { sex: string } {
    return this.form.getRawValue();
  }
}

/**
 * The box for a person's own notes, starting empty. It sends nothing; ask it for `value()`, which is the trimmed notes or
 * null when the box is blank. It is not part of `PersonForm`, since a person added inline from a picker takes no notes.
 */
@Component({
  selector: 'app-person-notes-field',
  imports: [ReactiveFormsModule, HlmFieldImports, HlmTextarea],
  template: `
    <hlm-field>
      <label hlmFieldLabel for="person-notes">Notes</label>
      <textarea hlmTextarea id="person-notes" rows="4" class="min-h-20 resize-y" [formControl]="notes"></textarea>
    </hlm-field>
  `,
})
export class PersonNotesField {
  protected readonly notes = new FormControl('', { nonNullable: true });

  /** Fills the box with the notes a person already has. */
  set(notes: string | null): void {
    this.notes.setValue(notes ?? '');
  }

  value(): string | null {
    return textOrNull(this.notes.value);
  }
}

/**
 * The fields of a new person: the name as written, its typed parts, sex. It holds no Save button
 * and sends nothing; the dialog around it asks for `value()` when the user saves.
 */
@Component({
  selector: 'app-person-form',
  imports: [NameFields, PersonDetailsFields, HlmFieldImports],
  template: `
    <div hlmFieldGroup>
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
