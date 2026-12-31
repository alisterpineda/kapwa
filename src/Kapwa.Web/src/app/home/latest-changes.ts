import { Component, computed, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { map } from 'rxjs';
import { agoText } from '../core/ago';
import { ApiService } from '../core/api.service';
import { loadOnOpen, readyValue } from '../core/route-load';
import { changeWords } from './change-words';
import { WidgetCard } from './widget-card';
import { recentCount, widgetTitle } from './widgets';

/** What was saved to the tree last, a line for each save: who made it, what it did and how long ago. */
@Component({
  selector: 'app-latest-changes-widget',
  imports: [RouterLink, WidgetCard],
  template: `
    <app-widget-card [heading]="title" [empty]="rows()?.length === 0 ? 'Nothing has been saved to the tree yet.' : null" [state]="latest.state()" what="the latest changes" (again)="latest.reload()">
      <ul class="divide-y divide-border">
        @for (row of rows(); track row.batchId) {
          <li class="flex items-start justify-between gap-3 py-1.5">
            <div class="min-w-0 wrap-anywhere">
              <p>
                @for (part of row.line; track $index) {
                  @if (part.link) {
                    <a class="font-medium no-underline hover:underline" [routerLink]="part.link">{{ part.text }}</a>
                  } @else {
                    <span>{{ part.text }}</span>
                  }
                }
              </p>
              @if (row.counts) {
                <p class="text-muted-foreground">{{ row.counts }}</p>
              }
            </div>
            <time class="shrink-0 pt-0.5 text-xs text-muted-foreground" [attr.datetime]="row.at">{{ row.ago }}</time>
          </li>
        }
      </ul>
    </app-widget-card>
  `,
})
export class LatestChangesWidget {
  protected readonly title = widgetTitle('latest-changes');
  private readonly api = inject(ApiService);

  protected readonly latest = loadOnOpen(() => this.api.latestChanges(recentCount).pipe(map(({ changes }) => ({ changes, now: new Date() }))));
  private readonly read = readyValue(this.latest.state);
  protected readonly rows = computed(() => {
    const read = this.read();
    return read?.changes.map((change) => ({ batchId: change.batchId, at: change.at, ago: agoText(change.at, read.now), ...changeWords(change) }));
  });
}
