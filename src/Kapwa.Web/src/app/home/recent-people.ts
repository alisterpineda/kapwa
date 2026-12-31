import { Component, inject } from '@angular/core';
import { ApiService } from '../core/api.service';
import { loadOnOpen, readyValue } from '../core/route-load';
import { PersonListItem } from '../persons/person-list-item';
import { WidgetCard } from './widget-card';
import { recentCount, widgetTitle } from './widgets';

/** The people added last. */
@Component({
  selector: 'app-recent-people-widget',
  imports: [PersonListItem, WidgetCard],
  template: `
    <app-widget-card [heading]="title" [link]="{ text: 'All', path: '/persons' }" [empty]="people()?.results?.length === 0 ? 'No people yet.' : null" [state]="added.state()" what="the recent people" (again)="added.reload()">
      @if (people(); as found) {
        <ul class="divide-y divide-border">
          @for (hit of found.results; track hit.id) {
            <li [appPersonListItem]="hit"></li>
          }
        </ul>
      }
    </app-widget-card>
  `,
})
export class RecentPeopleWidget {
  protected readonly title = widgetTitle('recent-people');
  private readonly api = inject(ApiService);

  protected readonly added = loadOnOpen(() => this.api.recentPersons(recentCount));
  protected readonly people = readyValue(this.added.state);
}
