import { Component, computed, inject, signal, viewChild } from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule } from '@angular/forms';
import { BrnDialogRef, injectBrnDialogContext } from '@spartan-ng/brain/dialog';
import { HlmAlert } from '@spartan-ng/helm/alert';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmDialogImports } from '@spartan-ng/helm/dialog';
import { HlmFieldImports } from '@spartan-ng/helm/field';
import { HlmNativeSelectImports } from '@spartan-ng/helm/native-select';
import { HlmToggleGroupImports } from '@spartan-ng/helm/toggle-group';
import { EditService } from '../core/edit.service';
import { label, relationshipTypeLabel } from '../core/labels';
import { NewRelative } from '../core/models';
import { parentChildStatuses, parentChildTypes } from '../core/vocabulary';
import { CitationChooser } from '../edit/citation-chooser';
import { SavesWhileOpen } from '../edit/open-dialog';
import { PersonPicker } from '../edit/person-picker';
import { SaveState } from '../edit/save-state';

export interface RelativeContext {
  personId: string;
  relation: NewRelative['relation'];
  /** Who the relative is added to, as the dialog's title names them. */
  personName: string;
}

/** Adds a parent, spouse or child to a person, a parent or child cited by the citations chosen. Closes with `true` once the server has saved it. */
@Component({
  selector: 'app-relative-dialog',
  imports: [CitationChooser, PersonPicker, ReactiveFormsModule, HlmAlert, HlmButton, HlmFieldImports, HlmNativeSelectImports, HlmToggleGroupImports, HlmDialogImports],
  host: { class: 'grid gap-6' },
  template: `
    <hlm-dialog-header>
      <h2 hlmDialogTitle>{{ title }}</h2>
    </hlm-dialog-header>
    <form hlmFieldGroup novalidate [formGroup]="form" (submit)="save($event)">
      <app-person-picker />
      @if (context.relation !== 'spouse') {
        <hlm-field>
          <label hlmFieldLabel for="relative-type">Type</label>
          <hlm-native-select selectId="relative-type" formControlName="relationshipType">
            @for (type of types; track type) {
              <option hlmNativeSelectOption [value]="type">{{ typeLabel(type) }}</option>
            }
          </hlm-native-select>
        </hlm-field>
        <hlm-field aria-labelledby="relative-status-label">
          <span hlmFieldTitle id="relative-status-label">Status</span>
          <div
            hlmToggleGroup
            type="single"
            variant="outline"
            spacing="2"
            aria-labelledby="relative-status-label"
            [nullable]="false"
            [value]="status()"
            (valueChange)="choose($event)"
          >
            @for (option of statuses; track option) {
              <button hlmToggleGroupItem type="button" class="data-[state=on]:border-primary" [value]="option">{{ label(option) }}</button>
            }
          </div>
        </hlm-field>
        <app-citation-chooser [people]="people()" (wrote)="context.savedWhileOpen?.()" />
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
  protected readonly context = injectBrnDialogContext<RelativeContext & SavesWhileOpen>();
  private readonly picker = viewChild.required(PersonPicker);
  private readonly chooser = viewChild(CitationChooser);
  /** The people a citation of the tie should name: the person whose page this is, and the relative once one in the tree is chosen. */
  protected readonly people = computed(() => {
    const relative = this.picker().chosenPerson();
    const page = { id: this.context.personId, name: this.context.personName };
    return relative && relative.id !== page.id ? [page, relative] : [page];
  });
  protected readonly title =
    this.context.relation === 'spouse' ? 'Add spouse' : `Add ${this.context.relation} of ${this.context.personName}`;

  protected readonly label = label;
  protected readonly typeLabel = relationshipTypeLabel;
  protected readonly types = parentChildTypes;
  protected readonly statuses = parentChildStatuses;

  protected readonly form = new FormGroup({
    relationshipType: new FormControl('birth', { nonNullable: true }),
  });
  protected readonly status = signal<string | null>(null);

  private readonly write = new SaveState();
  protected readonly saving = this.write.saving;
  protected readonly message = this.write.message;

  protected choose(value: unknown): void {
    this.status.set(typeof value === 'string' ? value : null);
  }

  protected save(event: Event): void {
    event.preventDefault();
    const who = this.picker().value();
    if (!who) {
      this.message.set('Choose a person, or describe a new one with a name.');
      return;
    }
    let relative: NewRelative = { relation: this.context.relation, ...who };
    if (this.context.relation !== 'spouse') {
      const status = this.status();
      if (!status) {
        this.message.set('Choose a status.');
        return;
      }
      const citations = this.chooser()?.value() ?? [];
      relative = { ...relative, ...this.form.getRawValue(), status, ...(citations.length > 0 ? { citations } : {}) };
    }
    this.write.run(this.edits.addRelative(this.context.personId, relative), () => this.ref.close(true));
  }
}
