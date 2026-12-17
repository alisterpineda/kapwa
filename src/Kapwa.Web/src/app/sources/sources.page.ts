import { DatePipe } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { Component, Signal, computed, inject } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { Router, RouterLink } from '@angular/router';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideListFilter, lucidePlus, lucideX } from '@ng-icons/lucide';
import { HlmAlert } from '@spartan-ng/helm/alert';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmDialogService } from '@spartan-ng/helm/dialog';
import { HlmDropdownMenuImports } from '@spartan-ng/helm/dropdown-menu';
import { HlmTableImports } from '@spartan-ng/helm/table';
import { EMPTY, catchError, distinctUntilChanged, map, of, switchMap } from 'rxjs';
import { SourceDialog } from '../citations/source-dialog';
import { ApiService } from '../core/api.service';
import { formatDate } from '../core/dates';
import { FilterChip, FilterChipConfig } from '../core/filter-chip';
import { ColumnsMenu, ListEmpty, ListPager, ListSearch, SortHeader } from '../core/list-chrome';
import { ListControllerColumn, createListController } from '../core/list-controller';
import { ListQuerySpec } from '../core/list-query';
import { SourceTableResult } from '../core/models';
import { SessionService } from '../core/session.service';
import { openEditDialog } from '../edit/open-dialog';

export const sourcesPageSize = 50;
export const sourcesColumnsKey = 'kapwa.sources.columns';

type SortKey = 'title' | 'date' | 'repositories' | 'citations' | 'files' | 'added';
type FilterKind = 'repository' | 'date' | 'citations' | 'files';
type ColumnKey = 'date' | 'repositories' | 'citations' | 'files' | 'added';

const fullSpec: ListQuerySpec<SortKey, FilterKind> = {
  sorts: ['title', 'date', 'repositories', 'citations', 'files', 'added'],
  defaultSort: 'added',
  defaultDir: 'desc',
  filters: {
    repository: 'pick',
    date: 'year',
    citations: 'presence',
    files: 'presence',
  },
};

const defaultColumns: readonly ColumnKey[] = ['date', 'repositories', 'citations', 'files'];
const filterKinds: FilterKind[] = ['repository', 'date', 'citations', 'files'];

const filterConfigs: Record<FilterKind, FilterChipConfig> = {
  repository: {
    title: 'Repository',
    pick: {
      findPlaceholder: 'Find a repository',
      listAriaLabel: 'Repositories',
      loadingText: 'Loading repositories…',
      emptyText: 'No repository matches.',
      pluralUnit: 'repositories',
    },
  },
  date: {
    title: 'Date',
    year: {
      unknownText: 'Sources with no date.',
    },
  },
  citations: {
    title: 'Citations',
    presence: { hasText: 'Sources with at least one citation.', noneText: 'Sources with no citations.' },
  },
  files: {
    title: 'Files',
    presence: { hasText: 'Sources with at least one file.', noneText: 'Sources with no files.' },
  },
};

type Loaded = { result: SourceTableResult; failed: false } | { result: null; failed: true };

/** Lists the sources in the tree as a filterable, sortable, paged table. */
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
  ],
  providers: [provideIcons({ lucideListFilter, lucidePlus, lucideX })],
  template: `
    @let q = ctrl.query();
    <header class="mb-4 flex items-center justify-between gap-2">
      <h1 class="text-2xl font-semibold">Sources</h1>
      @if (session.canEdit()) {
        <button hlmBtn type="button" (click)="create()"><ng-icon name="lucidePlus" />New source</button>
      }
    </header>

    <div class="flex flex-col gap-2.5">
      <div role="toolbar" aria-label="Search and filter sources" class="flex flex-wrap items-center gap-2">
        <app-list-search
          inputId="sources-search"
          placeholder="Search sources…"
          ariaLabel="Search sources by title"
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
              [options]="ctrl.optionsFor(chip.key, chip.filter.kind)"
              [labels]="ctrl.knownLabels()"
              [open]="ctrl.openFilter() === chip.key"
              [find]="ctrl.openFilter() === chip.key ? ctrl.pickFind() : ''"
              (openChange)="ctrl.openFilter.set($event ? chip.key : null); ctrl.pickFind.set('')"
              (findChange)="ctrl.pickFind.set($event)"
              (changed)="ctrl.changeFilter(chip.key, $any($event))"
              (removed)="ctrl.removeFilter(chip.key)"
            ></li>
          }
        </ul>
      }
    </div>

    @let state = loaded();
    @if (state?.failed) {
      <div hlmAlert variant="destructive" class="mt-4">Could not load the sources. Try again.</div>
    } @else if (state?.result; as list) {
      @if (list.total === 0) {
        <app-list-empty [narrowed]="ctrl.narrowed()" plural="sources" (reset)="ctrl.reset()" />
      } @else {
        <div hlmTableContainer class="sources mt-4 rounded-md border">
          <table hlmTable>
            <thead hlmTHead>
              <tr hlmTr>
                <th hlmTh scope="col" [attr.aria-sort]="ctrl.ariaSort('title')">
                  <app-sort-header label="Title" [active]="q.sort === 'title'" [dir]="q.dir" (sorted)="ctrl.sortBy('title')" />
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
              @for (source of list.results; track source.id) {
                <tr hlmTr>
                  <td hlmTd class="whitespace-normal">
                    <a class="font-medium no-underline hover:underline" [routerLink]="['/sources', source.id]">{{ source.untrusted.title }}</a>
                  </td>
                  @for (column of ctrl.shownColumns(); track column.key) {
                    <td hlmTd [class.text-end]="column.numeric" [class.tabular-nums]="column.numeric">
                      @switch (column.key) {
                        @case ('date') {
                          <span class="whitespace-nowrap" [class.text-muted-foreground]="!source.date">{{ source.date ? formatDate(source.date.normalized) : '—' }}</span>
                        }
                        @case ('repositories') {
                          <span [class.text-muted-foreground]="!source.repositoryCount">{{ source.repositoryCount }}</span>
                        }
                        @case ('citations') {
                          <span [class.text-muted-foreground]="!source.citationCount">{{ source.citationCount }}</span>
                        }
                        @case ('files') {
                          <span [class.text-muted-foreground]="!source.fileCount">{{ source.fileCount ?? '—' }}</span>
                        }
                        @case ('added') {
                          <span class="text-muted-foreground whitespace-nowrap">{{ source.addedAt | date: 'mediumDate' }}</span>
                        }
                      }
                    </td>
                  }
                </tr>
              }
            </tbody>
          </table>
        </div>
        <app-list-pager [page]="list.page" [pageSize]="list.pageSize" [total]="list.total" singular="source" plural="sources" (pageChange)="ctrl.goToPage($event)" />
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
export class SourcesPage {
  protected readonly session = inject(SessionService);
  private readonly api = inject(ApiService);
  private readonly dialogs = inject(HlmDialogService);
  private readonly router = inject(Router);

  protected readonly filterConfigs = filterConfigs;
  protected readonly formatDate = formatDate;

  private readonly columns: ListControllerColumn<ColumnKey, SortKey>[] = [
    { key: 'date', label: 'Date', sort: 'date' },
    { key: 'repositories', label: 'Repositories', sort: 'repositories', numeric: true },
    { key: 'citations', label: 'Citations', sort: 'citations', numeric: true },
    { key: 'files', label: 'Files', sort: 'files', numeric: true, visible: () => this.showsFiles() },
    { key: 'added', label: 'Added', sort: 'added' },
  ];

  protected readonly ctrl = createListController<SortKey, FilterKind, ColumnKey>({
    spec: fullSpec,
    filterKinds,
    filterVisible: (kind): boolean => this.showsFiles() || kind !== 'files',
    columns: this.columns,
    defaultColumns,
    columnsStorageKey: sourcesColumnsKey,
    pageSize: sourcesPageSize,
    loadPickOptions: (_kind, params) =>
      this.api.sourceRepositories(params).pipe(map((r) => r.options.map((o) => ({ value: o.id, label: o.untrusted.label, count: o.count })))),
  });

  protected readonly loaded = toSignal(
    toObservable(this.ctrl.requestParams).pipe(
      distinctUntilChanged((a, b) => JSON.stringify(a) === JSON.stringify(b)),
      switchMap((params) =>
        this.api.listSources(params).pipe(
          map((result): Loaded => ({ result, failed: false })),
          catchError((err: unknown) => {
            // An audience without source files cannot filter or sort by files: strip those params from a shared link and reload.
            const q = this.ctrl.query();
            const hasFilesParam = q.sort === 'files' || q.filters.some((f) => f.kind === 'files');
            if (err instanceof HttpErrorResponse && err.status === 400 && hasFilesParam) {
              this.ctrl.navigate({
                ...q,
                filters: q.filters.filter((f) => f.kind !== 'files'),
                sort: q.sort === 'files' ? 'added' : q.sort,
                dir: q.sort === 'files' ? 'desc' : q.dir,
                page: 1,
              });
              return EMPTY;
            }
            return of<Loaded>({ result: null, failed: true });
          }),
        ),
      ),
    ),
  );

  protected readonly showsFiles: Signal<boolean> = computed(() => this.loaded()?.result?.showsFiles ?? this.session.canEdit());

  protected create(): void {
    openEditDialog<string>(this.dialogs, SourceDialog, { title: '', notes: null, date: null }, (id) => void this.router.navigate(['/sources', id]));
  }
}
