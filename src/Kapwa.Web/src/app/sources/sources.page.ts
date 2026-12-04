import { Component, inject } from '@angular/core';
import { ApiService } from '../core/api.service';
import { ListColumn, recordLink } from '../core/data-table';
import { SearchHit, SearchResult } from '../core/models';
import { RecentOrSearch } from '../core/recent-or-search';
import { RecordList } from '../core/record-list';

/** How many sources the page lists before a search. */
export const sourcesListed = 50;

/** Lists the sources added last, and searches sources by title. */
@Component({
  imports: [RecordList],
  template: `
    <header class="mb-4 flex items-center justify-between gap-2">
      <h1 class="text-2xl font-semibold">Sources</h1>
    </header>
    <app-record-list noun="sources" searchLabel="Search sources by title" [list]="list" [columns]="columns" [rowId]="rowId" />
  `,
})
export class SourcesPage {
  private readonly api = inject(ApiService);

  protected readonly list = new RecentOrSearch<SearchResult>((q) => (q === null ? this.api.recentSources(sourcesListed) : this.api.search(q, 'source')));
  protected readonly columns: ListColumn<SearchHit>[] = [
    { id: 'title', header: 'Title', cell: ({ row }) => recordLink(['/sources', row.original.id], row.original.untrusted.nameAsWritten ?? '') },
  ];
  protected readonly rowId = (hit: SearchHit) => hit.id;
}
