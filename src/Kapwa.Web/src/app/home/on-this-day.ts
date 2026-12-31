import { Component, computed, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { ApiService } from '../core/api.service';
import { dayAndMonth, localToday } from '../core/dates';
import { joinedList, label } from '../core/labels';
import { HomeEventView } from '../core/models';
import { loadOnOpen, readyValue } from '../core/route-load';
import { relatedName } from '../persons/person-lines';
import { WidgetCard } from './widget-card';
import { widgetTitle } from './widgets';

/** The tree's events whose date falls on today's day and month in an earlier year, the oldest first. */
@Component({
  selector: 'app-on-this-day-widget',
  imports: [RouterLink, WidgetCard],
  template: `
    <app-widget-card [heading]="title" [empty]="events()?.total === 0 ? 'Nothing in the tree is dated ' + day + '.' : null" [state]="read.state()" what="the events of this day" (again)="read.reload()">
      @if (events(); as found) {
        <ul class="divide-y divide-border">
          @for (event of found.events; track event.factId) {
            <li class="py-1.5 wrap-anywhere">
              <a class="font-medium no-underline hover:underline" [routerLink]="['/persons', event.people[0].personId]">{{ wordsOf(event) }}</a>
              <div class="text-muted-foreground">{{ whenAndWhere(event) }}</div>
            </li>
          }
        </ul>
        @if (more(); as count) {
          <p class="mt-1.5 text-muted-foreground">and {{ count }} more</p>
        }
      }
    </app-widget-card>
  `,
})
export class OnThisDayWidget {
  private readonly api = inject(ApiService);

  /** The reader's date as the page opened, which stays the day shown past midnight. */
  private readonly today = localToday();
  protected readonly day = dayAndMonth(this.today);
  protected readonly title = `${widgetTitle('on-this-day')}, ${this.day}`;

  protected readonly read = loadOnOpen(() => this.api.homeDay(this.today));
  protected readonly events = readyValue(this.read.state);
  /** How many events there are past the ones listed. */
  protected readonly more = computed(() => {
    const found = this.events();
    return found ? found.total - found.events.length : 0;
  });

  protected wordsOf(event: HomeEventView): string {
    return `${label(event.type)} of ${joinedList(event.people.map(relatedName))}`;
  }

  protected whenAndWhere(event: HomeEventView): string {
    const year = String(Number(event.date.sortDate.slice(0, 4)));
    return event.place ? `${year} · ${event.place.name}` : year;
  }
}
