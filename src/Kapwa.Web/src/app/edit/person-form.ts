import { Component, ElementRef, afterNextRender, booleanAttribute, computed, input, signal, viewChild } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucidePlus } from '@ng-icons/lucide';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmFieldImports } from '@spartan-ng/helm/field';
import { HlmInput } from '@spartan-ng/helm/input';
import { FormControl, FormGroup, ReactiveFormsModule } from '@angular/forms';
import { HlmNativeSelectImports } from '@spartan-ng/helm/native-select';
import { HlmTextarea } from '@spartan-ng/helm/textarea';
import { map, merge, startWith, switchMap } from 'rxjs';
import { label, nameTypeLabel, sexLabel } from '../core/labels';
import { NewPerson, NewPersonName } from '../core/models';
import { namePartTypes, nameTypes, particularSurnamePartTypes, sexes } from '../core/vocabulary';
import { PartText, inWrittenOrder, suggestedSplit } from './name-parts';
import { textOrNull } from './save-state';

type PartGroup = FormGroup<{ type: FormControl<string>; value: FormControl<string> }>;

const partGroup = (type: string, value = ''): PartGroup =>
  new FormGroup({
    type: new FormControl(type, { nonNullable: true }),
    value: new FormControl(value, { nonNullable: true }),
  });

const hasText = (part: PartGroup): boolean => part.controls.value.value.trim() !== '';

/**
 * The fields of a person's name: the full name, its given names and surname, and any other typed parts. While the given
 * names and surname are blank it suggests them from the full name, and fills them only when the user takes the suggestion.
 * It holds no Save button and sends nothing; the page or dialog around it asks for `value()` when the user saves.
 */
@Component({
  selector: 'app-name-fields',
  imports: [ReactiveFormsModule, NgIcon, HlmButton, HlmFieldImports, HlmInput, HlmNativeSelectImports],
  providers: [provideIcons({ lucidePlus })],
  template: `
    <div hlmFieldGroup [formGroup]="form">
      <hlm-field>
        <label hlmFieldLabel for="person-name">Name</label>
        <input hlmInput id="person-name" type="text" autocomplete="off" formControlName="nameAsWritten" [forceInvalid]="showBlankName()" />
        @if (showBlankName()) {
          <hlm-field-error forceShow>Enter a name.</hlm-field-error>
        }
        @if (suggestion(); as split) {
          <p hlmFieldDescription class="suggestion">
            <button hlmBtn type="button" variant="link" class="h-auto p-0 text-left whitespace-normal" (click)="take(split)">
              Use given names “{{ split.given }}”, surname “{{ split.surname }}”?
            </button>
          </p>
        }
      </hlm-field>

      <div class="grid gap-3">
        <div class="grid gap-3 sm:grid-cols-2">
          <hlm-field>
            <label hlmFieldLabel for="person-given">Given names</label>
            <input #givenBox hlmInput id="person-given" type="text" autocomplete="off" [formControl]="given().controls.value" />
          </hlm-field>
          @if (surname(); as part) {
            <hlm-field>
              <label hlmFieldLabel for="person-surname">Surname</label>
              <input hlmInput id="person-surname" type="text" autocomplete="off" [formControl]="part.controls.value" />
            </hlm-field>
          }
        </div>
        @for (part of others(); track part; let i = $index) {
          <div class="flex flex-wrap items-center gap-2 sm:flex-nowrap" [formGroup]="part">
            <label class="sr-only" [for]="'person-part-type-' + i">Part type</label>
            <hlm-native-select class="w-auto flex-1 sm:w-40 sm:flex-none" [selectId]="'person-part-type-' + i" formControlName="type">
              @for (type of types; track type) {
                <option hlmNativeSelectOption [value]="type">{{ label(type) }}</option>
              }
            </hlm-native-select>
            <input hlmInput class="order-last min-w-0 basis-full sm:order-none sm:flex-1 sm:basis-0" type="text" aria-label="Part value" formControlName="value" />
            <button hlmBtn type="button" variant="ghost" size="sm" class="text-muted-foreground hover:text-destructive shrink-0" aria-label="Remove part" (click)="removePart(part)">Remove</button>
          </div>
        }
        <div class="flex items-center justify-between gap-2">
          <p hlmFieldDescription class="text-xs">Used to sort and filter people.</p>
          <button hlmBtn type="button" variant="ghost" size="xs" class="text-muted-foreground hover:text-foreground gap-1" (click)="addPart()">
            <ng-icon name="lucidePlus" class="text-xs" aria-hidden="true" />
            <span>Add part</span>
          </button>
        </div>
      </div>

      @if (typed()) {
        <hlm-field>
          <label hlmFieldLabel for="person-name-type">Name type</label>
          <hlm-native-select selectId="person-name-type" formControlName="type">
            <option hlmNativeSelectOption value="">Not specified</option>
            @for (type of nameTypes; track type) {
              <option hlmNativeSelectOption [value]="type">{{ nameTypeLabel(type) }}</option>
            }
          </hlm-native-select>
        </hlm-field>
      }
    </div>
  `,
})
export class NameFields {
  /** Whether the user may say what type of name it is, which `value()` then always gives. */
  readonly typed = input(false, { transform: booleanAttribute });

  protected readonly label = label;
  protected readonly nameTypeLabel = nameTypeLabel;
  protected readonly types = namePartTypes;
  protected readonly nameTypes = nameTypes;

  /** Every part in order, those shown as the given names and surname boxes among them. */
  private readonly parts = signal<PartGroup[]>([partGroup('given'), partGroup('surname')]);

  /** The part in the given names box. */
  protected readonly given = signal(this.parts()[0]);
  /** The part in the surname box, or null when the name says which surnames it holds. */
  protected readonly surname = signal<PartGroup | null>(this.parts()[1]);
  /** The parts shown as rows, each with its type. */
  protected readonly others = computed(() => this.parts().filter((part) => part !== this.given() && part !== this.surname()));

  protected readonly form = new FormGroup({
    nameAsWritten: new FormControl('', { nonNullable: true }),
    type: new FormControl('', { nonNullable: true }),
  });

  private readonly name = toSignal(this.form.controls.nameAsWritten.valueChanges, { initialValue: '' });

  /** Whether any part has text, kept current as the user types in one. */
  private readonly hasParts = toSignal(
    toObservable(this.parts).pipe(
      switchMap((parts) => merge(...parts.map((part) => part.valueChanges)).pipe(startWith(null), map(() => parts.some(hasText)))),
    ),
    { initialValue: false },
  );

  /** The given names and surname the full name most likely holds, while no part is filled. */
  protected readonly suggestion = computed(() => (this.hasParts() || !this.surname() ? null : suggestedSplit(this.name())));

  /** Whether the fields have been asked for their value while the name is blank. */
  protected readonly showBlankName = signal(false);

  private readonly givenBox = viewChild.required<ElementRef<HTMLInputElement>>('givenBox');

  /** Fills the fields with a name that already exists. */
  set(name: { nameAsWritten: string; parts: PartText[]; type: string | null }): void {
    const parts = name.parts.map((part) => partGroup(part.type, part.value));
    const ofType = (type: string) => parts.find((part) => part.controls.type.value === type);
    let given = ofType('given');
    if (!given) {
      given = partGroup('given');
      parts.unshift(given);
    }
    let surname = ofType('surname') ?? null;
    if (!surname && !parts.some((part) => particularSurnamePartTypes.includes(part.controls.type.value))) {
      surname = partGroup('surname');
      parts.splice(parts.indexOf(given) + 1, 0, surname);
    }
    this.given.set(given);
    this.surname.set(surname);
    this.parts.set(parts);
    this.form.setValue({ nameAsWritten: name.nameAsWritten, type: name.type ?? '' });
  }

  /** Fills the given names and surname with a suggestion, and moves to them, since the suggestion goes. */
  protected take(split: { given: string; surname: string }): void {
    this.given().controls.value.setValue(split.given);
    this.surname()?.controls.value.setValue(split.surname);
    this.givenBox().nativeElement.focus();
  }

  protected addPart(): void {
    this.parts.update((parts) => [...parts, partGroup(namePartTypes[0])]);
  }

  protected removePart(part: PartGroup): void {
    this.parts.update((parts) => parts.filter((p) => p !== part));
  }

  /**
   * What has been entered, as plain data: the name as typed, its type and the parts that have text. Unlike `value()` it
   * shows no error for a blank name.
   */
  entered() {
    const { nameAsWritten, type } = this.form.getRawValue();
    const parts = this.parts()
      .filter(hasText)
      .map((part) => part.getRawValue());
    return { nameAsWritten, type, parts };
  }

  /** The name the user wrote, or null while it is blank. Parts left without text are dropped, the rest in the order the name writes them. */
  value(): NewPersonName | null {
    const { nameAsWritten, type } = this.form.getRawValue();
    const name = nameAsWritten.trim();
    this.showBlankName.set(name === '');
    if (name === '') {
      return null;
    }
    const filled = this.parts()
      .filter(hasText)
      .map((part) => ({ type: part.controls.type.value, value: part.controls.value.value.trim() }));
    const nameParts = inWrittenOrder(name, filled);
    return {
      nameAsWritten: name,
      ...(nameParts.length > 0 ? { nameParts } : {}),
      ...(this.typed() ? { type: type || null } : {}),
    };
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

  /** What has been entered, as plain data. */
  entered(): { sex: string } {
    return this.form.getRawValue();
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

  /** What has been entered: the text in the box as typed. */
  entered(): string {
    return this.notes.value;
  }

  value(): string | null {
    return textOrNull(this.notes.value);
  }
}

/**
 * The fields of a new person: the name with its parts, and the sex. It holds no Save button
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
  /** The name the fields start with, or blank for none. A later change to it does nothing. */
  readonly name = input('');

  private readonly nameFields = viewChild.required(NameFields);
  private readonly details = viewChild.required(PersonDetailsFields);

  constructor() {
    // The fields exist once the view is built.
    afterNextRender(() => {
      const name = this.name();
      if (name.trim() !== '') {
        this.nameFields().set({ nameAsWritten: name, parts: [], type: null });
      }
    });
  }

  /** What has been entered, as plain data, or null while the form is as blank as it starts. */
  entered() {
    const name = this.nameFields().entered();
    const details = this.details().entered();
    const blank = name.nameAsWritten === '' && name.parts.length === 0 && details.sex === 'unknown';
    return blank ? null : { ...name, ...details };
  }

  /** The person the user described, or null while the name is blank. Parts left without text are dropped. */
  value(): NewPerson | null {
    const name = this.nameFields().value();
    return name ? { ...name, ...this.details().value() } : null;
  }
}
