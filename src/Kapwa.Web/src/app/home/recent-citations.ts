import { Component, inject } from '@angular/core';
import { CitationListItem } from '../citations/citation-list-item';
import { ApiService } from '../core/api.service';
import { loadOnOpen, readyValue } from '../core/route-load';
import { WidgetCard } from './widget-card';
import { recentCount, widgetTitle } from './widgets';

/** The citations added last. */
@Component({
  selector: 'app-recent-citations-widget',
  imports: [CitationListItem, WidgetCard],
  template: `
    <app-widget-card [heading]="title" [link]="{ text: 'All', path: '/citations' }" [empty]="citations()?.results?.length === 0 ? 'No citations yet.' : null" [state]="added.state()" what="the recent citations" (again)="added.reload()">
      @if (citations(); as found) {
        <ul class="divide-y divide-border">
          @for (citation of found.results; track citation.citationId) {
            <li [appCitationListItem]="citation"></li>
          }
        </ul>
      }
    </app-widget-card>
  `,
})
export class RecentCitationsWidget {
  protected readonly title = widgetTitle('recent-citations');
  private readonly api = inject(ApiService);

  protected readonly added = loadOnOpen(() => this.api.citations(null, recentCount));
  protected readonly citations = readyValue(this.added.state);
}
