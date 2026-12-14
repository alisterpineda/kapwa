import { Component, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { HlmButton } from '@spartan-ng/helm/button';
import { ApiService } from '../core/api.service';
import { ListColumn, recordLink } from '../core/data-table';
import { citationLocator } from '../core/locator';
import { CitationListItem, CitationListResult } from '../core/models';
import { SessionService } from '../core/session.service';
import { RecentOrSearch } from '../core/recent-or-search';
import { RecordList } from '../core/record-list';

/** How many citations the page lists, before a search and after one. */
export const citationsListed = 50;

/** Lists the citations added last, searches citations by source title or name, and leads to the page that creates one. */
@Component({
  imports: [RouterLink, HlmButton, RecordList],
  template: `
    <header class="mb-4 flex items-center justify-between gap-2">
      <h1 class="text-2xl font-semibold">Citations</h1>
      @if (session.canEdit()) {
        <a hlmBtn routerLink="/citations/new">New citation</a>
      }
    </header>
    <app-record-list
      noun="citations"
      moreFound="citations"
      searchLabel="Search citations by source title or name"
      [list]="list"
      [columns]="columns"
      [rowId]="rowId"
    />
  `,
})
export class CitationsPage {
  protected readonly session = inject(SessionService);
  private readonly api = inject(ApiService);

  protected readonly list = new RecentOrSearch<CitationListResult>((q) => this.api.citations(q, citationsListed));
  protected readonly columns: ListColumn<CitationListItem>[] = [
    { id: 'source', header: 'Source', cell: ({ row }) => recordLink(['/citations', row.original.citationId], row.original.untrusted.sourceTitle) },
    { id: 'locator', header: 'Where', cell: ({ row }) => citationLocator(row.original) ?? '' },
    { id: 'names', header: 'Names', cell: ({ row }) => row.original.untrusted.names.join(', ') },
  ];
  protected readonly rowId = (citation: CitationListItem) => citation.citationId;
}
