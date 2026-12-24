import { Component, computed, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { MemoTableItem } from '../core/models';

/** Names the memos linked to one fact or relationship, on its row. It draws nothing when no memo links to it. */
@Component({
  selector: 'app-memo-line',
  imports: [RouterLink],
  host: { class: 'block text-xs text-muted-foreground', '[class.hidden]': '!linked().length' },
  template: `
    @if (linked().length) {
      Memos: @for (memo of linked(); track memo.id; let last = $last) {<a class="hover:underline" [routerLink]="['/memos', memo.id]">{{ memo.untrusted.title }}</a>{{ last ? '' : ', ' }}}
    }
  `,
})
export class MemoLine {
  /** Every memo linked to the person whose page the row is on. */
  readonly memos = input.required<MemoTableItem[]>();
  /** Which of a memo's lists holds the row's record. */
  readonly by = input.required<'factIds' | 'relationshipIds'>();
  readonly recordId = input.required<string>();

  protected readonly linked = computed(() => this.memos().filter((memo) => memo[this.by()].includes(this.recordId())));
}
