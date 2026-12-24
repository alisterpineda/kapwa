import { Component, computed, inject, signal, viewChild } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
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
import { associationPhrase, label, readsBothWays } from '../core/labels';
import { AssociationView } from '../core/models';
import { associationRoles } from '../core/vocabulary';
import { CitationChooser } from '../edit/citation-chooser';
import { EditDialog, trackChanges } from '../edit/dialog-changes';
import { citationPeople } from '../edit/new-citation-dialog';
import { SavesWhileOpen } from '../edit/open-dialog';
import { PersonPicker } from '../edit/person-picker';
import { SaveState, textOrNull } from '../edit/save-state';
import { relatedName } from './person-lines';

export interface AssociationContext {
  /** The person whose page the dialog opens from. */
  personId: string;
  personName: string;
  /** The association record to edit; left out to add one. */
  association?: AssociationView;
}

/**
 * Adds an association record between the person and someone in the tree, or edits one: the role, which of the two held
 * it, the notes and the citations. An association keeps its two people once saved, so editing changes the role, the
 * notes and the citations only. Closes with `true` once the server has saved it.
 */
@Component({
  selector: 'app-association-dialog',
  imports: [
    CitationChooser,
    PersonPicker,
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
      <h2 hlmDialogTitle>{{ editing ? 'Edit association' : 'Add association' }}</h2>
    </hlm-dialog-header>
    <form hlmFieldGroup novalidate [formGroup]="form" (submit)="save($event)">
      @if (!editing) {
        <app-person-picker [describes]="false" />
      }
      <hlm-field>
        <label hlmFieldLabel for="association-role">Role</label>
        <hlm-native-select selectId="association-role" formControlName="role" [forceInvalid]="roleMissing()">
          @if (!editing) {
            <option hlmNativeSelectOption value="" disabled>Choose a role</option>
          }
          @for (role of roles; track role) {
            <option hlmNativeSelectOption [value]="role">{{ roleLabel(role) }}</option>
          }
        </hlm-native-select>
        @if (roleMissing()) {
          <hlm-field-error forceShow>Choose a role.</hlm-field-error>
        }
      </hlm-field>
      @if (context.association; as association) {
        <p class="association-people text-sm">{{ phrase(role(), $any(association.side)) }} {{ otherName() }}</p>
      } @else if (asksSide()) {
        <fieldset hlmFieldSet>
          <legend hlmFieldLegend variant="label">{{ context.personName }} was</legend>
          <hlm-radio-group name="association-side" [value]="side()" (valueChange)="side.set($any($event))">
            @for (option of sides; track option) {
              <hlm-field orientation="horizontal">
                <hlm-radio [value]="option" [inputId]="'association-side-' + option"><hlm-radio-indicator indicator /></hlm-radio>
                <label hlmFieldLabel class="font-normal" [for]="'association-side-' + option">{{ sideLabel(option) }}</label>
              </hlm-field>
            }
          </hlm-radio-group>
        </fieldset>
      }
      <hlm-field>
        <label hlmFieldLabel for="association-notes">Notes</label>
        <textarea hlmTextarea id="association-notes" rows="3" formControlName="notes"></textarea>
      </hlm-field>
      <app-citation-chooser [people]="people()" [links]="context.association?.citations ?? []" (wrote)="context.savedWhileOpen?.()" />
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
export class AssociationDialog implements EditDialog {
  private readonly edits = inject(EditService);
  protected readonly ref = inject<BrnDialogRef<boolean>>(BrnDialogRef);
  protected readonly context = injectBrnDialogContext<AssociationContext & SavesWhileOpen>();
  private readonly picker = viewChild(PersonPicker);
  private readonly chooser = viewChild(CitationChooser);

  protected readonly editing = this.context.association !== undefined;
  protected readonly roles = associationRoles;
  protected readonly roleLabel = label;
  protected readonly phrase = associationPhrase;

  protected readonly form = new FormGroup({
    role: new FormControl(this.context.association?.role ?? '', { nonNullable: true }),
    notes: new FormControl(this.context.association?.untrusted.notes ?? '', { nonNullable: true }),
  });
  protected readonly role = toSignal(this.form.controls.role.valueChanges, { initialValue: this.form.controls.role.value });
  /**
   * Whether the dialog asks which of the two held the role: it does for a role whose words differ by side, and for other,
   * whose notes can give the tie a direction its words do not. Friend, neighbour and relative mean the same from either
   * person, so the person whose page this is holds them. No side is asked before a role is chosen.
   */
  protected readonly asksSide = computed(() => this.role() !== '' && (this.role() === 'other' || !readsBothWays(this.role())));

  /** Whether Save was pressed on a new association with no role chosen. */
  private readonly showNoRole = signal(false);
  protected readonly roleMissing = computed(() => this.showNoRole() && this.role() === '');

  /** Which of the two held the role: held when the person whose page this is did, about when the other person did. */
  protected readonly sides = ['held', 'about'] as const;
  protected readonly side = signal<'held' | 'about'>('held');

  /** The other person: the association's, or the one chosen from the tree. */
  private readonly other = computed(() => {
    const association = this.context.association;
    if (association?.otherPerson) {
      return { id: association.otherPerson.personId, name: relatedName(association.otherPerson) };
    }
    return this.picker()?.chosenPerson() ?? null;
  });
  protected readonly otherName = computed(() => this.other()?.name ?? '…');

  /** A side's words; where the role's words read the same both ways, they add who held it. */
  protected sideLabel(side: 'held' | 'about'): string {
    const words = `${associationPhrase(this.role(), side)} ${this.otherName()}`;
    return readsBothWays(this.role()) ? `${words} (${side === 'held' ? 'held by this person' : 'held by them'})` : words;
  }

  /** The people a citation of the association should name: the person whose page this is, and the other person once known. */
  protected readonly people = computed(() => citationPeople({ id: this.context.personId, name: this.context.personName }, this.other()));

  private readonly write = new SaveState();
  protected readonly saving = this.write.saving;
  protected readonly message = this.write.message;
  readonly changes = trackChanges(
    () => [this.picker()?.entered() ?? null, this.form.getRawValue(), this.side(), this.chooser()?.entered() ?? null],
    this.write.saving,
  );

  protected save(event: Event): void {
    event.preventDefault();
    const { role, notes } = this.form.getRawValue();
    const association = this.context.association;
    if (association?.associationId) {
      this.write.run(
        this.edits.updateAssociation(association.associationId, { role, notes: textOrNull(notes), ...this.chooser()!.changes() }),
        () => this.ref.close(true),
      );
      return;
    }

    this.showNoRole.set(role === '');
    const other = this.other();
    this.message.set(other ? null : 'Choose a person in the tree.');
    if (!other || role === '') {
      return;
    }
    const held = !this.asksSide() || this.side() === 'held';
    const [from, to] = held ? [this.context.personId, other.id] : [other.id, this.context.personId];
    const note = textOrNull(notes);
    const citations = this.chooser()?.value() ?? [];
    this.write.run(
      this.edits.addAssociation(from, {
        toPersonId: to,
        role,
        ...(note !== null ? { notes: note } : {}),
        ...(citations.length > 0 ? { citations } : {}),
      }),
      () => this.ref.close(true),
    );
  }
}
