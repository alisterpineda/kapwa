import { Component, afterNextRender, inject, signal, viewChild } from '@angular/core';
import { FormArray, FormControl, FormGroup, ReactiveFormsModule } from '@angular/forms';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucidePlus } from '@ng-icons/lucide';
import { BrnDialogRef, injectBrnDialogContext } from '@spartan-ng/brain/dialog';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmFieldImports } from '@spartan-ng/helm/field';
import { HlmInput } from '@spartan-ng/helm/input';
import { HlmTextarea } from '@spartan-ng/helm/textarea';
import { switchMap } from 'rxjs';
import { EditService } from '../core/edit.service';
import { EditDialog, trackChanges } from '../edit/dialog-changes';
import { EditDialogShell } from '../edit/edit-dialog-shell';
import { existingPlace } from '../edit/place-choice';
import { PlacePicker } from '../edit/place-picker';
import { SaveState, textOrNull } from '../edit/save-state';

/** The place being edited, or nothing for a new one. `parent` starts the picker. */
export interface PlaceContext {
  place?: { id: string; name: string; alternativeNames: string[]; notes: string | null; parent: { id: string; name: string } | null };
}

/**
 * Creates a place, or renames one, moves it under another and edits its notes. Closes with the place's ID once the server has saved it,
 * which is the new place's ID for a new one.
 */
@Component({
  selector: 'app-place-dialog',
  imports: [ReactiveFormsModule, NgIcon, EditDialogShell, PlacePicker, HlmButton, HlmFieldImports, HlmInput, HlmTextarea],
  providers: [provideIcons({ lucidePlus })],
  template: `
    <app-edit-dialog-shell
      [title]="context.place ? 'Edit place' : 'New place'"
      [message]="message()"
      [saving]="saving()"
      (saved)="save($event)"
      (cancelled)="ref.close(undefined)"
    >
      <div class="contents" [formGroup]="form">
        <hlm-field>
          <label hlmFieldLabel for="place-name">Name</label>
          <input hlmInput id="place-name" type="text" formControlName="name" [forceInvalid]="showBlankName()" />
          @if (showBlankName()) {
            <hlm-field-error forceShow>Enter a name.</hlm-field-error>
          }
        </hlm-field>
        <fieldset hlmFieldSet class="gap-3" role="group" aria-labelledby="place-other-names-label">
          <div class="flex items-center justify-between gap-2">
            <legend hlmFieldLegend variant="label" id="place-other-names-label" class="mb-0">Other names</legend>
            <button hlmBtn type="button" variant="ghost" size="xs" (click)="addOther()">
              <ng-icon name="lucidePlus" data-icon="inline-start" aria-hidden="true" />
              <span>Add another name</span>
            </button>
          </div>
          @if (others.controls.length > 0) {
            <div formArrayName="others" class="grid gap-2">
              @for (other of others.controls; track other; let i = $index) {
                <div class="flex items-center gap-1.5">
                  <input hlmInput class="flex-1" type="text" aria-label="Other name" [formControlName]="i" />
                  <button hlmBtn type="button" variant="ghost" size="sm" (click)="makeMain(i)">Make main</button>
                  <button hlmBtn type="button" variant="ghost" size="sm" class="hover:text-destructive" aria-label="Remove other name" (click)="removeOther(i)">Remove</button>
                </div>
              }
            </div>
          }
        </fieldset>
        <app-place-picker label="Inside" />
        <hlm-field>
          <label hlmFieldLabel for="place-notes">Notes</label>
          <textarea hlmTextarea id="place-notes" rows="3" formControlName="notes"></textarea>
        </hlm-field>
      </div>
    </app-edit-dialog-shell>
  `,
})
export class PlaceDialog implements EditDialog {
  private readonly edits = inject(EditService);
  protected readonly ref = inject<BrnDialogRef<string>>(BrnDialogRef);
  protected readonly context = injectBrnDialogContext<PlaceContext>();
  private readonly picker = viewChild.required(PlacePicker);

  protected readonly others = new FormArray(
    (this.context.place?.alternativeNames ?? []).map((name) => new FormControl(name, { nonNullable: true })),
  );

  protected readonly form = new FormGroup({
    name: new FormControl(this.context.place?.name ?? '', { nonNullable: true }),
    others: this.others,
    notes: new FormControl(this.context.place?.notes ?? '', { nonNullable: true }),
  });

  /** Whether Save was pressed while the name is blank. */
  protected readonly showBlankName = signal(false);

  private readonly write = new SaveState();
  protected readonly saving = this.write.saving;
  protected readonly message = this.write.message;
  readonly changes = trackChanges(() => {
    const { name, notes, others } = this.form.getRawValue();
    // A box added for another name and left empty is nothing entered.
    return { name, notes, others: others.filter((other) => other.trim() !== ''), parent: this.picker().entered() };
  }, this.write.saving);

  constructor() {
    const parent = this.context.place?.parent;
    afterNextRender(() => this.picker().value.set(parent ? existingPlace(parent.id, parent.name) : null));
  }

  protected addOther(): void {
    this.others.push(new FormControl('', { nonNullable: true }));
  }

  protected removeOther(index: number): void {
    this.others.removeAt(index);
  }

  /** Swaps the other name with the main name; nothing is sent until Save. */
  protected makeMain(index: number): void {
    const other = this.others.at(index);
    const main = this.form.controls.name;
    const mainName = main.value;
    main.setValue(other.value);
    other.setValue(mainName);
  }

  protected save(event: Event): void {
    event.preventDefault();
    const { name: typed, notes: typedNotes } = this.form.getRawValue();
    const name = textOrNull(typed);
    this.showBlankName.set(name === null);
    if (name === null) {
      return;
    }
    const alternativeNames = this.others.getRawValue().flatMap((other) => textOrNull(other) ?? []);
    const notes = textOrNull(typedNotes);
    const place = this.context.place;
    const parent = this.picker().resolve();
    if (place) {
      this.write.run(
        parent.pipe(switchMap((parentPlaceId) => this.edits.updatePlace(place.id, { name, parentPlaceId, alternativeNames, notes }))),
        () => this.ref.close(place.id),
      );
    } else {
      this.write.run(
        parent.pipe(switchMap((parentPlaceId) => this.edits.createPlace({ name, parentPlaceId, alternativeNames, notes }))),
        ({ id }) => this.ref.close(id),
      );
    }
  }
}
