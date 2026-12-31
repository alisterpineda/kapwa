import { DatePipe } from '@angular/common';
import { Component, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucidePlus } from '@ng-icons/lucide';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmTableImports } from '@spartan-ng/helm/table';
import { ApiService } from '../core/api.service';
import { FilterChipConfig } from '../core/filter-chip';
import { AddFilterMenu, ColumnsMenu, FilterChipList, ListEmpty, ListPager, ListSearch, ResetFilters, SortHeader } from '../core/list-chrome';
import { ListControllerColumn, createListController } from '../core/list-controller';
import { ListFailed } from '../core/list-failed';
import { createListLoader } from '../core/list-loader';
import { ListQuerySpec } from '../core/list-query';
import { SessionService } from '../core/session.service';
import { WebLink } from '../core/web-link';
import { NewRecords } from '../edit/new-records';

export const repositoriesPageSize = 50;
export const repositoriesColumnsKey = 'kapwa.repositories.columns';

type SortKey = 'name' | 'sources' | 'added';
type FilterKind = 'sources' | 'link';
type ColumnKey = 'link' | 'sources' | 'added';

const querySpec: ListQuerySpec<SortKey, FilterKind> = {
  sorts: ['name', 'sources', 'added'],
  defaultSort: 'added',
  defaultDir: 'desc',
  filters: {
    sources: 'presence',
    link: 'presence',
  },
};

const columns: ListControllerColumn<ColumnKey, SortKey>[] = [
  { key: 'link', label: 'Link', sort: null },
  { key: 'sources', label: 'Sources', sort: 'sources', numeric: true },
  { key: 'added', label: 'Added', sort: 'added' },
];

const defaultColumns: readonly ColumnKey[] = ['link', 'sources'];
const filterKinds: FilterKind[] = ['sources', 'link'];

const filterConfigs: Record<FilterKind, FilterChipConfig> = {
  sources: {
    title: 'Sources',
    presence: { hasText: 'Repositories holding at least one source.', noneText: 'Repositories holding no sources.' },
  },
  link: {
    title: 'Link',
    presence: { hasText: 'Repositories with a website link.', noneText: 'Repositories with no website link.' },
  },
};

/** Lists the repositories in the tree as a filterable, sortable, paged table. */
@Component({
  imports: [
    AddFilterMenu,
    ColumnsMenu,
    DatePipe,
    FilterChipList,
    HlmButton,
    HlmTableImports,
    ListEmpty,
    ListFailed,
    ListPager,
    ListSearch,
    NgIcon,
    ResetFilters,
    RouterLink,
    SortHeader,
    WebLink,
  ],
  providers: [provideIcons({ lucidePlus })],
  template: `
    @let q = ctrl.query();
    <header class="mb-4 flex items-center justify-between gap-2">
      <h1 class="text-2xl font-semibold">Repositories</h1>
      @if (session.canEdit()) {
        <button hlmBtn type="button" (click)="newRecords.create('repositories')"><ng-icon name="lucidePlus" />New repository</button>
      }
    </header>

    <div class="flex flex-col gap-2.5">
      <div role="toolbar" aria-label="Search and filter repositories" class="flex flex-wrap items-center gap-2">
        <app-list-search
          inputId="repositories-search"
          placeholder="Search repositories…"
          ariaLabel="Search repositories by name"
          [value]="ctrl.searchText()"
          (valueChange)="ctrl.typed($event)"
          (apply)="ctrl.applySearch()"
          (clear)="ctrl.clearSearch()"
        />
        <app-add-filter-menu [addable]="ctrl.addable()" [configs]="filterConfigs" (added)="ctrl.addFilter($any($event))" />
        <app-reset-filters [shown]="ctrl.narrowed()" (reset)="ctrl.reset()" />
        <app-columns-menu
          class="ms-auto"
          [columns]="ctrl.availableColumns()"
          [shown]="ctrl.shown()"
          (toggle)="ctrl.toggleColumn($any($event))"
          (resetToDefault)="ctrl.resetColumns()"
        />
      </div>
      <app-filter-chip-list [ctrl]="ctrl" [configs]="filterConfigs" />
    </div>

    @let state = loaded();
    @if (state?.failed) {
      <app-list-failed class="mt-4" what="the repositories" (again)="list.reload()" />
    } @else if (state?.result; as list) {
      @if (list.total === 0) {
        <app-list-empty [narrowed]="ctrl.narrowed()" plural="repositories" (reset)="ctrl.reset()" />
      } @else {
        <div hlmTableContainer class="repositories mt-4 rounded-md border">
          <table hlmTable>
            <thead hlmTHead>
              <tr hlmTr>
                <th hlmTh scope="col" [attr.aria-sort]="ctrl.ariaSort('name')">
                  <app-sort-header label="Name" [active]="q.sort === 'name'" [dir]="q.dir" (sorted)="ctrl.sortBy('name')" />
                </th>
                @for (column of ctrl.shownColumns(); track column.key) {
                  <th hlmTh scope="col" [attr.aria-sort]="column.sort ? ctrl.ariaSort(column.sort) : null" [class.text-end]="column.numeric">
                    @if (column.sort; as sort) {
                      <app-sort-header [label]="column.label" [active]="q.sort === sort" [dir]="q.dir" [numeric]="!!column.numeric" (sorted)="ctrl.sortBy(sort)" />
                    } @else {
                      {{ column.label }}
                    }
                  </th>
                }
              </tr>
            </thead>
            <tbody hlmTBody>
              @for (repo of list.results; track repo.id) {
                <tr hlmTr>
                  <td hlmTd class="whitespace-normal">
                    <a class="font-medium no-underline hover:underline" [routerLink]="['/repositories', repo.id]">{{ repo.untrusted.name }}</a>
                  </td>
                  @for (column of ctrl.shownColumns(); track column.key) {
                    <td hlmTd [class.text-end]="column.numeric" [class.tabular-nums]="column.numeric">
                      @switch (column.key) {
                        @case ('link') {
                          @if (repo.untrusted.url; as url) {
                            <app-web-link [url]="url" />
                          } @else {
                            <span class="text-muted-foreground">—</span>
                          }
                        }
                        @case ('sources') {
                          <span [class.text-muted-foreground]="!repo.sourceCount">{{ repo.sourceCount }}</span>
                        }
                        @case ('added') {
                          <span class="text-muted-foreground">{{ repo.addedAt | date: 'mediumDate' }}</span>
                        }
                      }
                    </td>
                  }
                </tr>
              }
            </tbody>
          </table>
        </div>
        <app-list-pager [page]="list.page" [pageSize]="list.pageSize" [total]="list.total" singular="repository" plural="repositories" (pageChange)="ctrl.goToPage($event)" />
      }
    }
  `,
})
export class RepositoriesPage {
  protected readonly session = inject(SessionService);
  private readonly api = inject(ApiService);
  protected readonly newRecords = inject(NewRecords);

  protected readonly filterConfigs = filterConfigs;

  protected readonly ctrl = createListController<SortKey, FilterKind, ColumnKey>({
    spec: querySpec,
    filterKinds,
    columns,
    defaultColumns,
    columnsStorageKey: repositoriesColumnsKey,
    pageSize: repositoriesPageSize,
  });

  protected readonly list = createListLoader({
    params: this.ctrl.requestParams,
    load: (params) => this.api.listRepositories(params),
  });
  protected readonly loaded = this.list.loaded;
}
