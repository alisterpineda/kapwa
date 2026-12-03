import { Component, computed, inject } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { FormControl, FormGroup, ReactiveFormsModule } from '@angular/forms';
import { BrnDialogRef, injectBrnDialogContext } from '@spartan-ng/brain/dialog';
import { startWith } from 'rxjs';
import { HlmAlert } from '@spartan-ng/helm/alert';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmDialogImports } from '@spartan-ng/helm/dialog';
import { HlmInput } from '@spartan-ng/helm/input';
import { HlmLabel } from '@spartan-ng/helm/label';
import { HlmNativeSelectImports } from '@spartan-ng/helm/native-select';
import { EditService } from '../core/edit.service';
import { label } from '../core/labels';
import { parentChildStatuses, relationshipKinds, relationshipTypesFor } from '../core/vocabulary';
import { blankToUndefined, SaveState } from '../edit/save-state';
import { EntryPeopleContext, EntryPersonSelect } from './entry-person-select';

/** Adds a parent-child or couple relationship the entry states between two people it names. Closes with `true` once saved. */
@Component({
  selector: 'app-add-relationship-dialog',
  imports: [EntryPersonSelect, ReactiveFormsModule, HlmAlert, HlmButton, HlmInput, HlmLabel, HlmNativeSelectImports, HlmDialogImports],
  host: { class: 'grid gap-6' },
  template: `
    <hlm-dialog-header>
      <h2 hlmDialogTitle>Add relationship</h2>
    </hlm-dialog-header>
    <form class="grid gap-6" novalidate [formGroup]="form" (submit)="save($event)">
      <div class="grid gap-2">
        <label hlmLabel for="add-relationship-kind">Kind</label>
        <hlm-native-select selectId="add-relationship-kind" formControlName="kind">
          @for (kind of kinds; track kind) {
            <option hlmNativeSelectOption [value]="kind">{{ label(kind) }}</option>
          }
        </hlm-native-select>
      </div>
      <app-entry-person-select selectId="add-relationship-from" [label]="parentChild() ? 'Parent' : 'First person'" [control]="form.controls.fromPersonId" [people]="context.people" />
      <app-entry-person-select selectId="add-relationship-to" [label]="parentChild() ? 'Child' : 'Second person'" [control]="form.controls.toPersonId" [people]="context.people" />
      <div class="grid gap-2">
        <label hlmLabel for="add-relationship-type">Type</label>
        <hlm-native-select selectId="add-relationship-type" formControlName="relationshipType">
          @for (type of types(); track type) {
            <option hlmNativeSelectOption [value]="type">{{ label(type) }}</option>
          }
        </hlm-native-select>
      </div>
      @if (parentChild()) {
        <div class="grid gap-2">
          <label hlmLabel for="add-relationship-status">Status</label>
          <hlm-native-select selectId="add-relationship-status" formControlName="status">
            @for (status of statuses; track status) {
              <option hlmNativeSelectOption [value]="status">{{ label(status) }}</option>
            }
          </hlm-native-select>
        </div>
      }
      <div class="grid gap-2">
        <label hlmLabel for="add-relationship-quote">Quoted words</label>
        <input hlmInput id="add-relationship-quote" type="text" formControlName="quote" />
      </div>
      <div class="grid gap-2">
        <label hlmLabel for="add-relationship-note">Note</label>
        <input hlmInput id="add-relationship-note" type="text" formControlName="note" />
      </div>
      @if (message(); as text) {
        <div hlmAlert variant="destructive" role="alert">{{ text }}</div>
      }
      <hlm-dialog-footer>
        <button hlmBtn type="button" variant="outline" (click)="ref.close(undefined)">Cancel</button>
        <button hlmBtn type="submit" [disabled]="saving() || !ready()">Save</button>
      </hlm-dialog-footer>
    </form>
  `,
})
export class AddRelationshipDialog {
  private readonly edits = inject(EditService);
  protected readonly ref = inject<BrnDialogRef<boolean>>(BrnDialogRef);
  protected readonly context = injectBrnDialogContext<EntryPeopleContext>();

  protected readonly label = label;
  protected readonly kinds = relationshipKinds;
  protected readonly statuses = parentChildStatuses;

  protected readonly form = new FormGroup({
    kind: new FormControl(relationshipKinds[0], { nonNullable: true }),
    fromPersonId: new FormControl('', { nonNullable: true }),
    toPersonId: new FormControl('', { nonNullable: true }),
    relationshipType: new FormControl(relationshipTypesFor(relationshipKinds[0])[0], { nonNullable: true }),
    status: new FormControl(parentChildStatuses[0], { nonNullable: true }),
    quote: new FormControl('', { nonNullable: true }),
    note: new FormControl('', { nonNullable: true }),
  });

  private readonly chosen = toSignal(this.form.valueChanges.pipe(startWith(this.form.getRawValue())), {
    initialValue: this.form.getRawValue(),
  });
  protected readonly parentChild = computed(() => this.chosen().kind === 'parent_child');
  protected readonly types = computed(() => relationshipTypesFor(this.chosen().kind ?? ''));
  protected readonly ready = computed(() => {
    const value = this.chosen();
    return !!value.fromPersonId && !!value.toPersonId && value.fromPersonId !== value.toPersonId;
  });

  private readonly write = new SaveState();
  protected readonly saving = this.write.saving;
  protected readonly message = this.write.message;

  constructor() {
    // The types differ by kind, so a kind change starts the type on the first of the new list.
    this.form.controls.kind.valueChanges.subscribe((kind) =>
      this.form.controls.relationshipType.setValue(relationshipTypesFor(kind)[0]),
    );
  }

  protected save(event: Event): void {
    event.preventDefault();
    if (!this.ready()) {
      return;
    }
    const form = this.form.getRawValue();
    this.write.run(
      this.edits.addCitedRelationship(this.context.citationId, {
        kind: form.kind,
        fromPersonId: form.fromPersonId,
        toPersonId: form.toPersonId,
        relationshipType: form.relationshipType,
        status: form.kind === 'parent_child' ? form.status : undefined,
        quote: blankToUndefined(form.quote),
        note: blankToUndefined(form.note),
      }),
      () => this.ref.close(true),
    );
  }
}
