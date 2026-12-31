import { Component, computed, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { ApiService } from '../core/api.service';
import { joinedList } from '../core/labels';
import { MemoTableItem } from '../core/models';
import { loadOnOpen, readyValue } from '../core/route-load';
import { relatedName } from '../persons/person-lines';
import { WidgetCard, WidgetLink } from './widget-card';
import { recentCount, widgetTitle } from './widgets';

/** The newest open memos, each with the people it is linked to. */
@Component({
  selector: 'app-open-memos-widget',
  imports: [RouterLink, WidgetCard],
  template: `
    <app-widget-card [heading]="title" [link]="all()" [empty]="memos()?.results?.length === 0 ? 'No open memos.' : null" [state]="open.state()" what="the open memos" (again)="open.reload()">
      @if (memos(); as found) {
        <ul class="divide-y divide-border">
          @for (memo of found.results; track memo.id) {
            <li class="py-1.5">
              <a class="font-medium no-underline hover:underline" [routerLink]="['/memos', memo.id]">{{ memo.untrusted.title }}</a>
              @if (memo.people.length > 0) {
                <div class="text-muted-foreground">About {{ namesOf(memo) }}</div>
              }
            </li>
          }
        </ul>
      }
    </app-widget-card>
  `,
})
export class OpenMemosWidget {
  protected readonly title = widgetTitle('open-memos');
  private readonly api = inject(ApiService);

  protected readonly open = loadOnOpen(() => this.api.listMemos({ state: 'open', pageSize: String(recentCount) }));
  protected readonly memos = readyValue(this.open.state);
  protected readonly all = computed<WidgetLink | null>(() => {
    const total = this.memos()?.total;
    return total ? { text: `All ${total}`, path: '/memos', query: { state: 'open' } } : null;
  });

  protected readonly namesOf = (memo: MemoTableItem) => joinedList(memo.people.map(relatedName));
}
