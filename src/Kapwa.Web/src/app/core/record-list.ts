import { Component, DestroyRef, effect, inject, input, signal, untracked } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router } from '@angular/router';
import { RowData } from '@tanstack/angular-table';
import { map } from 'rxjs';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmFieldImports } from '@spartan-ng/helm/field';
import { HlmInput } from '@spartan-ng/helm/input';
import { DataTable, ListColumn } from './data-table';
import { RecentOrSearch } from './recent-or-search';
import { HlmAlert } from '@spartan-ng/helm/alert';

/**
 * The body of a page that lists one kind of record: a search box, then a table of the records added last or of the
 * ones the search found, with what to say when there are none, more than shown, or the list could not be loaded. The
 * search is kept in the page's address as `?q=`: the list follows the address, and a search from the box replaces it.
 */
@Component({
  selector: 'app-record-list',
  imports: [HlmAlert, HlmButton, HlmFieldImports, HlmInput, DataTable],
  template: `
    @let state = list();
    <hlm-field>
      <label hlmFieldLabel [for]="noun() + '-search'">{{ searchLabel() }}</label>
      <div class="flex gap-2">
        <input
          #box
          hlmInput
          [id]="noun() + '-search'"
          class="min-w-0 flex-1"
          type="search"
          [value]="shownSearch()"
          (keydown.enter)="search(box.value)"
        />
        <button hlmBtn type="button" variant="outline" (click)="search(box.value)">Search</button>
      </div>
    </hlm-field>
    @if (state.failed()) {
      <div hlmAlert variant="destructive" class="mt-4">
        {{ state.query() === null ? 'Could not load the ' + noun() + '. Try again.' : 'The search failed. Try again.' }}
      </div>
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

  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  /** The search the address names, trimmed, or null when it names none. */
  private readonly addressSearch = toSignal(this.route.queryParamMap.pipe(map((params) => params.get('q')?.trim() || null)), {
    initialValue: null,
  });
  /** The search the list was last asked for, or null for the records added last, which the list loads first. */
  private searched: string | null = null;
  /** The text the box shows. */
  protected readonly shownSearch = signal('');

  constructor() {
    inject(DestroyRef).onDestroy(() => this.list().cancel());
    // The list follows the address when it names another search than the one the list was last asked for.
    effect(() => {
      const term = this.addressSearch();
      untracked(() => {
        if (term !== this.searched) {
          this.searched = term;
          this.shownSearch.set(term ?? '');
          this.list().search(term ?? '');
        }
      });
    });
  }

  /** Searches for the box's text, and puts it in the address in place of the search there. */
  protected search(text: string): void {
    const trimmed = text.trim();
    this.searched = trimmed === '' ? null : trimmed;
    this.shownSearch.set(trimmed);
    this.list().search(trimmed);
    void this.router.navigate([], {
      relativeTo: this.route,
      queryParams: { q: this.searched },
      queryParamsHandling: 'merge',
      replaceUrl: true,
    });
  }
}
