import { Component, inject, input, output, viewChild } from '@angular/core';
import { ApiService } from '../core/api.service';
import { unnamedPersonName } from '../core/labels';
import type { PersonToName } from './new-citation-dialog';
import { NewPerson, SearchHit } from '../core/models';
import { PersonForm } from './person-form';
import { PickerSearch } from './picker-search';
import { RecordPicker } from './record-picker';

/**
 * Picks a person: one a search finds, or a new one the user describes when `describes` allows it. It sends no write;
 * the dialog around it asks for `value()` when the user saves.
 */
@Component({
  selector: 'app-person-picker',
  imports: [PersonForm, RecordPicker],
  template: `
    <app-record-picker
      [found]="found"
      noun="person"
      plural="people"
      placeholder="Search people by name"
      [unnamed]="unnamedPersonName"
      [describes]="describes()"
      [except]="except()"
      (picked)="picked.emit($event)"
    >
      <ng-template><app-person-form /></ng-template>
    </app-record-picker>
  `,
})
export class PersonPicker {
  /** Whether the user may describe a new person; without it only a person in the tree can be chosen. */
  readonly describes = input(true);
  /** The ID of a person left out of the hits, or null to show them all. */
  readonly except = input<string | null>(null);
  /** The hit the user pressed. */
  readonly picked = output<SearchHit>();
  protected readonly found = new PickerSearch(inject(ApiService), 'person');
  private readonly picker = viewChild.required(RecordPicker);
  private readonly form = viewChild(PersonForm);

  protected readonly unnamedPersonName = unnamedPersonName;

  /** The person the user chose or described, or null while none is: nothing chosen, or a new person with no name. */
  value(): { personId: string } | { person: NewPerson } | null {
    if (this.picker().creating()) {
      const person = this.form()?.value();
      return person ? { person } : null;
    }
    const hit = this.picker().chosen();
    return hit ? { personId: hit.id } : null;
  }

  /**
   * What has been entered, as plain data: the chosen person's ID, or what was typed of a new person while one is
   * described, or null while neither is. A search in the box is nothing entered.
   */
  entered() {
    if (this.picker().creating()) {
      return this.form()?.entered() ?? null;
    }
    return this.picker().chosen()?.id ?? null;
  }

  /** The person in the tree the user chose, with their name, or null while none is or a new person is described. */
  chosenPerson(): PersonToName | null {
    const hit = this.picker().creating() ? null : this.picker().chosen();
    return hit ? { id: hit.id, name: hit.untrusted.nameAsWritten ?? unnamedPersonName } : null;
  }
}
