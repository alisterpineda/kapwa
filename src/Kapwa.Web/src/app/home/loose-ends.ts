import { Component, computed, inject } from '@angular/core';
import { Params, RouterLink } from '@angular/router';
import { forkJoin } from 'rxjs';
import { HlmItemImports } from '@spartan-ng/helm/item';
import { ApiService } from '../core/api.service';
import { loadOnOpen, readyValue } from '../core/route-load';
import { WidgetCard } from './widget-card';
import { widgetTitle } from './widgets';

/** One kind of loose end: how many there are, and the list of them. */
interface LooseEnd {
  count: number;
  title: string;
  about: string;
  path: string;
  query: Params;
  /** Whether it needs attention before the others. */
  pressing: boolean;
}

/** What is left to tidy up in the tree: how many there are of each kind, each leading to the list of them. */
@Component({
  selector: 'app-loose-ends-widget',
  imports: [HlmItemImports, RouterLink, WidgetCard],
  template: `
    <app-widget-card [heading]="title" [state]="counts.state()" what="the loose ends" (again)="counts.reload()">
      <ul class="-mx-2.5 -my-1">
        @for (end of ends(); track end.title) {
          <li>
            <a hlmItem size="xs" class="no-underline" [routerLink]="end.path" [queryParams]="end.query">
              <span hlmItemMedia class="min-w-8 justify-start text-lg font-semibold tabular-nums" [class.text-warning-foreground]="end.pressing">{{ end.count }}</span>
              <span hlmItemContent>
                <span hlmItemTitle>{{ end.title }}</span>
                <span hlmItemDescription>{{ end.about }}</span>
              </span>
            </a>
          </li>
        }
      </ul>
    </app-widget-card>
  `,
})
export class LooseEndsWidget {
  protected readonly title = widgetTitle('loose-ends');
  private readonly api = inject(ApiService);

  protected readonly counts = loadOnOpen(() =>
    forkJoin({
      issues: this.api.issueCounts(),
      citations: this.api.listCitations({ unlinked: 'has', pageSize: '1' }),
      persons: this.api.listPersons({ unsourced: 'has', pageSize: '1' }),
    }),
  );
  private readonly counted = readyValue(this.counts.state);

  protected readonly ends = computed<LooseEnd[]>(() => {
    const counted = this.counted();
    if (!counted) {
      return [];
    }
    const { issues, citations, persons } = counted;
    return [
      { count: issues.openPrivacy, title: 'Privacy issues', about: 'May expose someone living', path: '/issues', query: { category: 'privacy' }, pressing: issues.openPrivacy > 0 },
      { count: issues.open - issues.openPrivacy, title: 'Data issues', about: 'Dates or ties that disagree', path: '/issues', query: { category: 'data' }, pressing: false },
      { count: citations.total, title: 'Citations with unlinked names', about: 'Named, but not in the tree', path: '/citations', query: { unlinked: 'has' }, pressing: false },
      { count: persons.total, title: 'People with uncited facts', about: 'No citation behind them', path: '/persons', query: { unsourced: 'has' }, pressing: false },
    ];
  });
}
