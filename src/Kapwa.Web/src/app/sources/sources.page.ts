import { Component, inject } from '@angular/core';
import { Router } from '@angular/router';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmDialogService } from '@spartan-ng/helm/dialog';
import { SourceDialog } from '../citations/source-dialog';
import { ApiService } from '../core/api.service';
import { ListColumn, recordLink } from '../core/data-table';
import { SearchHit, SearchResult } from '../core/models';
import { RecentOrSearch } from '../core/recent-or-search';
import { RecordList } from '../core/record-list';
import { SessionService } from '../core/session.service';
import { openEditDialog } from '../edit/open-dialog';

/** How many sources the page lists before a search. */
export const sourcesListed = 50;

/** Lists the sources added last, and searches sources by title. */
@Component({
  imports: [HlmButton, RecordList],
  template: `
    <header class="mb-4 flex items-center justify-between gap-2">
      <h1 class="text-2xl font-semibold">Sources</h1>
      @if (session.canEdit()) {
        <button hlmBtn type="button" (click)="create()">New source</button>
      }
    </header>
    <app-record-list noun="sources" searchLabel="Search sources by title" [list]="list" [columns]="columns" [rowId]="rowId" />
  `,
})
export class SourcesPage {
  protected readonly session = inject(SessionService);
  private readonly api = inject(ApiService);
  private readonly dialogs = inject(HlmDialogService);
  private readonly router = inject(Router);

  protected readonly list = new RecentOrSearch<SearchResult>((q) => (q === null ? this.api.recentSources(sourcesListed) : this.api.search(q, 'source')));
  protected readonly columns: ListColumn<SearchHit>[] = [
    { id: 'title', header: 'Title', cell: ({ row }) => recordLink(['/sources', row.original.id], row.original.untrusted.nameAsWritten ?? '') },
  ];
  protected readonly rowId = (hit: SearchHit) => hit.id;

  protected create(): void {
    openEditDialog<string>(this.dialogs, SourceDialog, { title: '', notes: null, dateAsWritten: null, date: null, holdings: [] }, (id) => void this.router.navigate(['/sources', id]));
  }
}
