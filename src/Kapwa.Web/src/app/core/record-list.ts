import { Component, DestroyRef, inject, input } from '@angular/core';
import { RowData } from '@tanstack/angular-table';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmInput } from '@spartan-ng/helm/input';
import { HlmLabel } from '@spartan-ng/helm/label';
import { DataTable, ListColumn } from './data-table';
import { RecentOrSearch } from './recent-or-search';

/**
 * The body of a page that lists one kind of record: a search box, then a table of the records added last or of the
 * ones the search found, with what to say when there are none, more than shown, or the list could not be loaded.
 */
@Component({
  selector: 'app-record-list',
  imports: [HlmButton, HlmInput, HlmLabel, DataTable],
  template: `
    @let state = list();
    <div class="grid gap-2">
      <label hlmLabel [for]="noun() + '-search'">{{ searchLabel() }}</label>
      <div class="flex gap-2">
        <input #box hlmInput [id]="noun() + '-search'" class="min-w-0 flex-1" type="search" (keydown.enter)="state.search(box.value)" />
        <button hlmBtn type="button" variant="outline" (click)="state.search(box.value)">Search</button>
      </div>
    </div>
    @if (state.failed()) {
      <p class="text-destructive mt-4 text-sm" role="alert">
        {{ state.query() === null ? 'Could not load the ' + noun() + '. Try again.' : 'The search failed. Try again.' }}
      </p>
    } @else if (state.found(); as found) {
      @if (found.results.length === 0) {
        <p class="text-muted-foreground mt-4">{{ state.query() === null ? 'No ' + noun() + ' yet.' : 'No ' + noun() + ' match.' }}</p>
      } @else {
        @if (state.query() === null) {
          <h2 class="text-muted-foreground mt-6 text-sm font-medium">Added last</h2>
        }
        <app-data-table class="mt-2 block" [class]="noun()" [columns]="columns()" [rows]="found.results" [rowId]="rowId()" />
        @if (found.truncated) {
          <p class="text-muted-foreground mt-2 text-sm">
            {{
              state.query() === null
                ? 'There are more ' + noun() + ' than shown. Search to find the others.'
                : 'More ' + moreFound() + ' than shown. Narrow the search.'
            }}
          </p>
        }
      }
    }
  `,
})
export class RecordList<T extends RowData> {
  /** The records in the plural and in lower case, as the messages say them: "people". It also names the search box and the table. */
  readonly noun = input.required<string>();
  readonly searchLabel = input.required<string>();
  /** What a search found too many of, as the message says it. */
  readonly moreFound = input('matches');
  readonly list = input.required<RecentOrSearch<{ results: T[]; truncated: boolean }>>();
  readonly columns = input.required<ListColumn<T>[]>();
  readonly rowId = input.required<(row: T) => string>();

  constructor() {
    inject(DestroyRef).onDestroy(() => this.list().cancel());
  }
}
