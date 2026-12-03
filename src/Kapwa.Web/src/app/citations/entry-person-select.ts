import { Component, input } from '@angular/core';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { HlmLabel } from '@spartan-ng/helm/label';
import { HlmNativeSelectImports } from '@spartan-ng/helm/native-select';

/** A person the entry's names are linked to, with the name to show for them. */
export interface EntryPerson {
  personId: string;
  name: string;
}

/** What a dialog that adds something the entry states is opened with. */
export interface EntryPeopleContext {
  citationId: string;
  /** The people the entry's linked names stand for, each once. */
  people: EntryPerson[];
}

/** A labelled select over the people an entry's linked names stand for, starting on no choice. */
@Component({
  selector: 'app-entry-person-select',
  imports: [ReactiveFormsModule, HlmLabel, HlmNativeSelectImports],
  host: { class: 'grid gap-2' },
  template: `
    <label hlmLabel [for]="selectId()">{{ label() }}</label>
    <hlm-native-select [selectId]="selectId()" [formControl]="control()">
      <option hlmNativeSelectOption value="">Choose a person</option>
      @for (person of people(); track person.personId) {
        <option hlmNativeSelectOption [value]="person.personId">{{ person.name }}</option>
      }
    </hlm-native-select>
  `,
})
export class EntryPersonSelect {
  readonly selectId = input.required<string>();
  readonly label = input.required<string>();
  readonly control = input.required<FormControl<string>>();
  readonly people = input.required<EntryPerson[]>();
}
