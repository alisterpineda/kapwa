import { Component, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { sexLabel, unnamedPersonName } from '../core/labels';
import { SearchHit } from '../core/models';

/** One person in a list: their name, which leads to their page, how a source wrote it when the search matched that, and their sex. */
@Component({
  selector: 'li[appPersonListItem]',
  imports: [RouterLink],
  host: { class: 'py-1.5' },
  template: `
    @let hit = person();
    <a class="font-medium hover:underline" [routerLink]="['/persons', hit.id]">{{ hit.untrusted.nameAsWritten ?? unnamedPersonName }}</a>
    @if (hit.untrusted.writtenAs) {
      <span class="written-as">, written <i>"{{ hit.untrusted.writtenAs }}"</i> in {{ hit.untrusted.writtenInSourceTitle }}</span>
    }
    {{ ' ' }}<span class="text-muted-foreground">{{ sexLabel(hit.sex) }}</span>
  `,
})
export class PersonListItem {
  readonly person = input.required<SearchHit>({ alias: 'appPersonListItem' });

  protected readonly sexLabel = sexLabel;
  protected readonly unnamedPersonName = unnamedPersonName;
}
