import { Component, DestroyRef, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmInput } from '@spartan-ng/helm/input';
import { HlmLabel } from '@spartan-ng/helm/label';
import { ApiService } from '../core/api.service';
import { EntryListResult } from '../core/models';
import { RecentOrSearch } from '../core/recent-or-search';
import { EntryListItem } from './entry-list-item';

/** How many entries the page lists, before a search and after one. */
export const entriesListed = 50;

/** Lists the entries added last, searches entries by source title or name, and leads to the page that creates one. */
@Component({
  imports: [RouterLink, HlmButton, HlmInput, HlmLabel, EntryListItem],
  template: `
    <header class="mb-4 flex items-center justify-between gap-2">
      <h1 class="text-2xl font-semibold">Entries</h1>
      <a hlmBtn routerLink="/citations/new">New entry</a>
    </header>
    <div class="grid gap-2">
      <label hlmLabel for="entries-search">Search entries by source title or name</label>
      <div class="flex gap-2">
        <input #box hlmInput id="entries-search" class="min-w-0 flex-1" type="search" (keydown.enter)="search(box.value)" />
        <button hlmBtn type="button" variant="outline" (click)="search(box.value)">Search</button>
      </div>
    </div>
    @if (failed()) {
      <p class="text-destructive mt-4 text-sm" role="alert">{{ query() === null ? 'Could not load the entries. Try again.' : 'The search failed. Try again.' }}</p>
    } @else if (found(); as list) {
      @if (list.results.length === 0) {
        <p class="text-muted-foreground mt-4">{{ query() === null ? 'No entries yet.' : 'No entries match.' }}</p>
      } @else {
        @if (query() === null) {
          <h2 class="text-muted-foreground mt-6 text-sm font-medium">Added last</h2>
        }
        <ul class="entries mt-2 divide-y divide-border">
          @for (entry of list.results; track entry.citationId) {
            <li [appEntryListItem]="entry"></li>
          }
        </ul>
        @if (list.truncated) {
          <p class="text-muted-foreground mt-2 text-sm">
            {{ query() === null ? 'There are more entries than shown. Search to find the others.' : 'More entries than shown. Narrow the search.' }}
          </p>
        }
      }
    }
  `,
})
export class EntriesPage {
  private readonly api = inject(ApiService);
  private readonly list = new RecentOrSearch<EntryListResult>((q) => this.api.entries(q, entriesListed));

  protected readonly query = this.list.query;
  protected readonly found = this.list.found;
  protected readonly failed = this.list.failed;

  constructor() {
    inject(DestroyRef).onDestroy(() => this.list.cancel());
  }

  protected search(text: string): void {
    this.list.search(text);
  }
}
