import { Component, computed, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { ResearchNoteTableItem } from '../core/models';

/** Names the research notes linked to one fact or relationship, on its row. It draws nothing when no note links to it. */
@Component({
  selector: 'app-research-line',
  imports: [RouterLink],
  host: { class: 'block text-xs text-muted-foreground', '[class.hidden]': '!linked().length' },
  template: `
    @if (linked().length) {
      Research: @for (note of linked(); track note.id; let last = $last) {<a class="hover:underline" [routerLink]="['/research', note.id]">{{ note.untrusted.title }}</a>{{ last ? '' : ', ' }}}
    }
  `,
})
export class ResearchLine {
  /** Every note linked to the person whose page the row is on. */
  readonly research = input.required<ResearchNoteTableItem[]>();
  /** Which of a note's lists holds the row's record. */
  readonly by = input.required<'factIds' | 'relationshipIds'>();
  readonly recordId = input.required<string>();

  protected readonly linked = computed(() => this.research().filter((note) => note[this.by()].includes(this.recordId())));
}
