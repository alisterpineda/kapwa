import { Component, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { HlmButton } from '@spartan-ng/helm/button';
import { flexRenderComponent } from '@tanstack/angular-table';
import { ApiService } from '../core/api.service';
import { ListColumn } from '../core/data-table';
import { lifeStatusLabel, sexLabel } from '../core/labels';
import { SearchHit, SearchResult } from '../core/models';
import { SessionService } from '../core/session.service';
import { RecentOrSearch } from '../core/recent-or-search';
import { RecordList } from '../core/record-list';
import { PersonNameCell } from './person-name-cell';

/** How many persons the page lists before a search. */
export const peopleListed = 50;

/** Lists the persons added last, searches persons by name, and leads to the page that creates one. */
@Component({
  imports: [RouterLink, HlmButton, RecordList],
  template: `
    <header class="mb-4 flex items-center justify-between gap-2">
      <h1 class="text-2xl font-semibold">People</h1>
      @if (session.canEdit()) {
        <a hlmBtn routerLink="/persons/new">New person</a>
      }
    </header>
    <app-record-list noun="people" searchLabel="Search people by name" [list]="list" [columns]="columns" [rowId]="rowId" />
  `,
})
export class PeoplePage {
  protected readonly session = inject(SessionService);
  private readonly api = inject(ApiService);

  protected readonly list = new RecentOrSearch<SearchResult>((q) => (q === null ? this.api.recentPersons(peopleListed) : this.api.search(q)));
  protected readonly columns: ListColumn<SearchHit>[] = [
    { id: 'name', header: 'Name', cell: ({ row }) => flexRenderComponent(PersonNameCell, { inputs: { person: row.original } }) },
    { id: 'sex', header: 'Sex', cell: ({ row }) => sexLabel(row.original.sex) },
    { id: 'living', header: 'Living', cell: ({ row }) => row.original.lifeStatus ? lifeStatusLabel(row.original.lifeStatus) : '' },
  ];
  protected readonly rowId = (hit: SearchHit) => hit.id;
}
