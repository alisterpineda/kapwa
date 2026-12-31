import { Component, computed, inject } from '@angular/core';
import { map } from 'rxjs';
import { agoText } from '../core/ago';
import { KeptRecords } from '../core/kept-records';
import { loadOnOpen, readyValue } from '../core/route-load';
import { KeptRecord } from './kept-record';
import { WidgetCard } from './widget-card';
import { recentCount, widgetTitle } from './widgets';

/** The records the reader last opened, each with how long ago. */
@Component({
  selector: 'app-continue-widget',
  imports: [KeptRecord, WidgetCard],
  template: `
    <app-widget-card [heading]="title" [empty]="rows()?.length === 0 ? 'Records you open show here.' : null" [state]="opened.state()" what="what you last opened" (again)="opened.reload()">
      <ul class="-mx-2.5 -my-1">
        @for (row of rows(); track row.record.id) {
          <li [appKeptRecord]="row.record"><span class="pt-0.5 text-xs text-muted-foreground">{{ row.ago }}</span></li>
        }
      </ul>
    </app-widget-card>
  `,
})
export class ContinueWidget {
  protected readonly title = widgetTitle('continue');
  private readonly kept = inject(KeptRecords);

  protected readonly opened = loadOnOpen(() => this.kept.recent().pipe(map((records) => ({ records, now: new Date() }))));
  private readonly read = readyValue(this.opened.state);
  protected readonly rows = computed(() => {
    const read = this.read();
    return read && read.records.slice(0, recentCount).map((record) => ({ record, ago: agoText(record.openedAt, read.now) }));
  });
}
