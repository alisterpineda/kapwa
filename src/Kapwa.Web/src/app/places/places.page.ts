import { Component, inject } from '@angular/core';
import { Router } from '@angular/router';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmDialogService } from '@spartan-ng/helm/dialog';
import { ApiService } from '../core/api.service';
import { ListColumn, recordLink } from '../core/data-table';
import { SearchHit, SearchResult } from '../core/models';
import { RecentOrSearch } from '../core/recent-or-search';
import { RecordList } from '../core/record-list';
import { SessionService } from '../core/session.service';
import { openEditDialog } from '../edit/open-dialog';
import { PlaceDialog } from './place-dialog';

/** How many places the page lists before a search. */
export const placesListed = 50;

/** Lists the places added last, searches places by name, and creates one. */
@Component({
  imports: [HlmButton, RecordList],
  template: `
    <header class="mb-4 flex items-center justify-between gap-2">
      <h1 class="text-2xl font-semibold">Places</h1>
      @if (session.canEdit()) {
        <button hlmBtn type="button" (click)="create()">New place</button>
      }
    </header>
    <app-record-list noun="places" searchLabel="Search places by name" [list]="list" [columns]="columns" [rowId]="rowId" />
  `,
})
export class PlacesPage {
  protected readonly session = inject(SessionService);
  private readonly api = inject(ApiService);
  private readonly dialogs = inject(HlmDialogService);
  private readonly router = inject(Router);

  protected readonly list = new RecentOrSearch<SearchResult>((q) => (q === null ? this.api.recentPlaces(placesListed) : this.api.search(q, 'place')));
  protected readonly columns: ListColumn<SearchHit>[] = [
    { id: 'name', header: 'Name', cell: ({ row }) => {
        const { nameAsWritten, writtenAs } = row.original.untrusted;
        return recordLink(['/places', row.original.id], nameAsWritten ?? '', writtenAs ? `also written ${writtenAs}` : null);
      },
    },
  ];
  protected readonly rowId = (hit: SearchHit) => hit.id;

  protected create(): void {
    openEditDialog<string>(this.dialogs, PlaceDialog, {}, (id) => void this.router.navigate(['/places', id]));
  }
}
