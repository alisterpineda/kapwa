import { DatePipe } from '@angular/common';
import { Component, inject } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { Router, RouterLink } from '@angular/router';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideListFilter, lucidePlus, lucideX } from '@ng-icons/lucide';
import { HlmAlert } from '@spartan-ng/helm/alert';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmDialogService } from '@spartan-ng/helm/dialog';
import { HlmDropdownMenuImports } from '@spartan-ng/helm/dropdown-menu';
import { HlmTableImports } from '@spartan-ng/helm/table';
import { catchError, distinctUntilChanged, map, of, switchMap } from 'rxjs';
import { ApiService } from '../core/api.service';
import { FilterChip, FilterChipConfig } from '../core/filter-chip';
import { ColumnsMenu, ListEmpty, ListPager, ListSearch, SortHeader } from '../core/list-chrome';
import { ListControllerColumn, createListController } from '../core/list-controller';
import { ListQuerySpec } from '../core/list-query';
import { RepositoryTableResult } from '../core/models';
import { SessionService } from '../core/session.service';
import { WebLink } from '../core/web-link';
import { openEditDialog } from '../edit/open-dialog';
import { RepositoryDialog } from './repository-dialog';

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

type Loaded = { result: RepositoryTableResult; failed: false } | { result: null; failed: true };

/** Lists the repositories in the tree as a filterable, sortable, paged table. */
@Component({
  imports: [
    ColumnsMenu,
    DatePipe,
    FilterChip,
    HlmAlert,
    HlmButton,
    HlmDropdownMenuImports,
    HlmTableImports,
    ListEmpty,
    ListPager,
    ListSearch,
    NgIcon,
    RouterLink,
    SortHeader,
    WebLink,
  ],
  providers: [provideIcons({ lucideListFilter, lucidePlus, lucideX })],
  template: `
    @let q = ctrl.query();
    <header class="mb-4 flex items-center justify-between gap-2">
      <h1 class="text-2xl font-semibold">Repositories</h1>
      @if (session.canEdit()) {
        <button hlmBtn type="button" (click)="create()"><ng-icon name="lucidePlus" />New repository</button>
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
        @if (ctrl.addable().length > 0) {
          <button hlmBtn variant="outline" size="sm" type="button" [hlmDropdownMenuTrigger]="addMenu" align="start">
            <ng-icon name="lucideListFilter" />Filter
          </button>
        }
        @if (ctrl.narrowed()) {
          <button hlmBtn variant="ghost" size="sm" type="button" (click)="ctrl.reset()">Reset<ng-icon name="lucideX" /></button>
        }
        <app-columns-menu
          class="ms-auto"
          [columns]="ctrl.availableColumns()"
          [shown]="ctrl.shown()"
          (toggle)="ctrl.toggleColumn($any($event))"
          (resetToDefault)="ctrl.resetColumns()"
        />
      </div>
      @if (ctrl.chips().length > 0) {
        <ul class="flex flex-wrap gap-2" aria-label="Filters">
          @for (chip of ctrl.chips(); track chip.key) {
            <li
              appFilterChip
              [filter]="chip.filter"
              [config]="filterConfigs[chip.filter.kind]"
              [open]="ctrl.openFilter() === chip.key"
              (openChange)="ctrl.openFilter.set($event ? chip.key : null)"
              (changed)="ctrl.changeFilter(chip.key, $any($event))"
              (removed)="ctrl.removeFilter(chip.key)"
            ></li>
          }
        </ul>
      }
    </div>

    @let state = loaded();
    @if (state?.failed) {
      <div hlmAlert variant="destructive" class="mt-4">Could not load the repositories. Try again.</div>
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
                          <span class="text-muted-foreground whitespace-nowrap">{{ repo.addedAt | date: 'mediumDate' }}</span>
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

    <ng-template #addMenu>
      <hlm-dropdown-menu class="min-w-48">
        <div hlmDropdownMenuLabel class="text-muted-foreground text-xs font-normal">Filter by</div>
        @for (kind of ctrl.addable(); track kind) {
          <button hlmDropdownMenuItem type="button" (triggered)="ctrl.addFilter(kind)">{{ filterConfigs[kind].title }}</button>
        }
      </hlm-dropdown-menu>
    </ng-template>
  `,
})
export class RepositoriesPage {
  protected readonly session = inject(SessionService);
  private readonly api = inject(ApiService);
  private readonly dialogs = inject(HlmDialogService);
  private readonly router = inject(Router);

  protected readonly filterConfigs = filterConfigs;

  protected readonly ctrl = createListController<SortKey, FilterKind, ColumnKey>({
    spec: querySpec,
    filterKinds,
    columns,
    defaultColumns,
    columnsStorageKey: repositoriesColumnsKey,
    pageSize: repositoriesPageSize,
  });

  protected readonly loaded = toSignal(
    toObservable(this.ctrl.requestParams).pipe(
      distinctUntilChanged((a, b) => JSON.stringify(a) === JSON.stringify(b)),
      switchMap((params) =>
        this.api.listRepositories(params).pipe(
          map((result): Loaded => ({ result, failed: false })),
          catchError(() => of<Loaded>({ result: null, failed: true })),
        ),
      ),
    ),
  );

  protected create(): void {
    openEditDialog<string>(this.dialogs, RepositoryDialog, {}, (id) => void this.router.navigate(['/repositories', id]));
  }
}
