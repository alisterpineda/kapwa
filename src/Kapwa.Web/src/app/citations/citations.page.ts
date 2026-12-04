import { Component, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { HlmButton } from '@spartan-ng/helm/button';
import { ApiService } from '../core/api.service';
import { ListColumn, recordLink } from '../core/data-table';
import { entryLocator } from '../core/locator';
import { EntryListItem, EntryListResult } from '../core/models';
import { RecentOrSearch } from '../core/recent-or-search';
import { RecordList } from '../core/record-list';

/** How many entries the page lists, before a search and after one. */
export const entriesListed = 50;

/** Lists the entries added last, searches entries by source title or name, and leads to the page that creates one. */
@Component({
  imports: [RouterLink, HlmButton, RecordList],
  template: `
    <header class="mb-4 flex items-center justify-between gap-2">
      <h1 class="text-2xl font-semibold">Entries</h1>
      <a hlmBtn routerLink="/citations/new">New entry</a>
    </header>
    <app-record-list
      noun="entries"
      moreFound="entries"
      searchLabel="Search entries by source title or name"
      [list]="list"
      [columns]="columns"
      [rowId]="rowId"
    />
  `,
})
export class EntriesPage {
  private readonly api = inject(ApiService);

  protected readonly list = new RecentOrSearch<EntryListResult>((q) => this.api.entries(q, entriesListed));
  protected readonly columns: ListColumn<EntryListItem>[] = [
    { id: 'source', header: 'Source', cell: ({ row }) => recordLink(['/citations', row.original.citationId], row.original.untrusted.sourceTitle) },
    { id: 'locator', header: 'Where', cell: ({ row }) => entryLocator(row.original) },
    { id: 'names', header: 'Names', cell: ({ row }) => row.original.untrusted.names.join(', ') },
  ];
  protected readonly rowId = (entry: EntryListItem) => entry.citationId;
}
