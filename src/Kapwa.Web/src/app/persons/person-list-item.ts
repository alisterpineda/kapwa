import { Component, input } from '@angular/core';
import { sexLabel } from '../core/labels';
import { SearchHit } from '../core/models';
import { PersonNameCell } from './person-name-cell';

/** One person in a list: their name, which leads to their page, how a source wrote it when the search matched that, and their sex. */
@Component({
  selector: 'li[appPersonListItem]',
  imports: [PersonNameCell],
  host: { class: 'py-1.5' },
  template: `
    @let hit = person();
    <app-person-name-cell [person]="hit" />
    {{ ' ' }}<span class="text-muted-foreground">{{ sexLabel(hit.sex) }}</span>
  `,
})
export class PersonListItem {
  readonly person = input.required<SearchHit>({ alias: 'appPersonListItem' });

  protected readonly sexLabel = sexLabel;
}
