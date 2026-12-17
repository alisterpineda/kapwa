import { Component, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { unnamedPersonName } from '../core/labels';

/** What the cell needs of a person found in a search or listed. */
export interface NamedPerson {
  id: string;
  untrusted: { nameAsWritten: string | null; writtenAs?: string | null; writtenInSourceTitle?: string | null };
}

/** A person's name in a table, which leads to their page, and how a source wrote it when the search matched that. */
@Component({
  selector: 'app-person-name-cell',
  imports: [RouterLink],
  template: `
    @let hit = person();
    <a class="font-medium no-underline hover:underline" [routerLink]="['/persons', hit.id]">{{ hit.untrusted.nameAsWritten ?? unnamedPersonName }}</a>
    @if (hit.untrusted.writtenAs) {
      <span class="written-as">, written <i>"{{ hit.untrusted.writtenAs }}"</i> in {{ hit.untrusted.writtenInSourceTitle }}</span>
    }
  `,
})
export class PersonNameCell {
  readonly person = input.required<NamedPerson>();

  protected readonly unnamedPersonName = unnamedPersonName;
}
