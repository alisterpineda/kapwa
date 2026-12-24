import { Component, computed, inject, signal, viewChild } from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule } from '@angular/forms';
import { BrnDialogRef, injectBrnDialogContext } from '@spartan-ng/brain/dialog';
import { HlmAlert } from '@spartan-ng/helm/alert';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmDialogImports } from '@spartan-ng/helm/dialog';
import { HlmFieldImports } from '@spartan-ng/helm/field';
import { HlmNativeSelectImports } from '@spartan-ng/helm/native-select';
import { HlmRadioGroupImports } from '@spartan-ng/helm/radio-group';
import { HlmTextarea } from '@spartan-ng/helm/textarea';
import { EditService } from '../core/edit.service';
import { label, relationshipTypeLabel } from '../core/labels';
import { NewRelative } from '../core/models';
import { parentChildTypes } from '../core/vocabulary';
import { CitationChooser } from '../edit/citation-chooser';
import { EditDialog, trackChanges } from '../edit/dialog-changes';
import { citationPeople } from '../edit/new-citation-dialog';
import { SavesWhileOpen } from '../edit/open-dialog';
import { PersonPicker } from '../edit/person-picker';
import { RelationshipStatusField } from '../edit/relationship-status-field';
import { SaveState, textOrNull } from '../edit/save-state';

export interface RelativeContext {
  personId: string;
  relation: NewRelative['relation'];
  /** Who the relative is added to, as the dialog's title names them. */
  personName: string;
}

/** Adds a parent, a spouse or partner (as a marriage or a partnership) or a child to a person, a parent or child cited by the citations chosen. Closes with `true` once the server has saved it. */
@Component({
  selector: 'app-relative-dialog',
  imports: [
    CitationChooser,
    PersonPicker,
    RelationshipStatusField,
    ReactiveFormsModule,
    HlmAlert,
    HlmButton,
    HlmFieldImports,
    HlmNativeSelectImports,
    HlmRadioGroupImports,
    HlmTextarea,
    HlmDialogImports,
  ],
  host: { class: 'grid gap-6' },
  template: `
    <hlm-dialog-header>
      <h2 hlmDialogTitle>{{ title }}</h2>
    </hlm-dialog-header>
    <form hlmFieldGroup novalidate [formGroup]="form" (submit)="save($event)">
      <app-person-picker />
      @if (context.relation === 'spouse') {
        <fieldset hlmFieldSet>
          <legend hlmFieldLegend variant="label">Recorded as</legend>
          <hlm-radio-group name="relative-couple" [value]="coupleType()" (valueChange)="coupleType.set($any($event))">
            @for (type of coupleTypes; track type) {
              <hlm-field orientation="horizontal">
                <hlm-radio [value]="type" [inputId]="'relative-couple-' + type"><hlm-radio-indicator indicator /></hlm-radio>
                <label hlmFieldLabel class="font-normal" [for]="'relative-couple-' + type">{{ coupleLabel(type) }}</label>
              </hlm-field>
            }
          </hlm-radio-group>
        </fieldset>
      } @else {
        <div class="grid items-start gap-4 sm:grid-cols-2">
          <hlm-field>
            <label hlmFieldLabel for="relative-type">Type</label>
            <hlm-native-select selectId="relative-type" formControlName="relationshipType">
              @for (type of types; track type) {
                <option hlmNativeSelectOption [value]="type">{{ typeLabel(type) }}</option>
              }
            </hlm-native-select>
          </hlm-field>
          <app-relationship-status-field fieldId="relative-status" [(value)]="status" />
        </div>
      }
      <hlm-field>
        <label hlmFieldLabel for="relative-notes">Notes</label>
        <textarea hlmTextarea id="relative-notes" rows="3" formControlName="notes"></textarea>
      </hlm-field>
      @if (context.relation !== 'spouse') {
        <app-citation-chooser [people]="people()" (wrote)="context.savedWhileOpen?.()" />
      }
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
export class RelativeDialog implements EditDialog {
  private readonly edits = inject(EditService);
  protected readonly ref = inject<BrnDialogRef<boolean>>(BrnDialogRef);
  protected readonly context = injectBrnDialogContext<RelativeContext & SavesWhileOpen>();
  private readonly picker = viewChild.required(PersonPicker);
  private readonly chooser = viewChild(CitationChooser);
  /** The people a citation of the tie should name: the person whose page this is, and the relative once one in the tree is chosen. */
  protected readonly people = computed(() => {
    return citationPeople({ id: this.context.personId, name: this.context.personName }, this.picker().chosenPerson());
  });
  protected readonly title =
    this.context.relation === 'spouse' ? 'Add spouse or partner' : `Add ${this.context.relation} of ${this.context.personName}`;

  /** For a spouse or partner: the fact that records the couple. */
  protected readonly coupleTypes = ['marriage', 'partnership'] as const;
  protected readonly coupleType = signal<'marriage' | 'partnership'>('marriage');
  protected readonly coupleLabel = label;

  protected readonly typeLabel = relationshipTypeLabel;
  protected readonly types = parentChildTypes;

  protected readonly form = new FormGroup({
    relationshipType: new FormControl('birth', { nonNullable: true }),
    notes: new FormControl('', { nonNullable: true }),
  });
  protected readonly status = signal<string | null>(null);

  private readonly write = new SaveState();
  protected readonly saving = this.write.saving;
  protected readonly message = this.write.message;
  readonly changes = trackChanges(
    () => [
      this.picker().entered(),
      this.coupleType(),
      this.form.getRawValue(),
      this.status(),
      this.chooser()?.entered() ?? null,
    ],
    this.write.saving,
  );

  protected save(event: Event): void {
    event.preventDefault();
    const who = this.picker().value();
    if (!who) {
      this.message.set('Choose a person, or describe a new one with a name.');
      return;
    }
    const { relationshipType, notes } = this.form.getRawValue();
    const note = textOrNull(notes);
    let relative: NewRelative = { relation: this.context.relation, ...who, ...(note !== null ? { notes: note } : {}) };
    if (this.context.relation === 'spouse') {
      // A marriage is the server's default, so only a partnership is named.
      if (this.coupleType() === 'partnership') {
        relative = { ...relative, factType: 'partnership' };
      }
    } else {
      const status = this.status();
      const citations = this.chooser()?.value() ?? [];
      relative = { ...relative, relationshipType, ...(status !== null ? { status } : {}), ...(citations.length > 0 ? { citations } : {}) };
    }
    this.write.run(this.edits.addRelative(this.context.personId, relative), () => this.ref.close(true));
  }
}
