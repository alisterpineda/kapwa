import { DatePipe } from '@angular/common';
import { Component, effect, inject, untracked } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideListFilter, lucidePlus, lucideX } from '@ng-icons/lucide';
import { HlmAlert } from '@spartan-ng/helm/alert';
import { HlmBadge } from '@spartan-ng/helm/badge';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmDropdownMenuImports } from '@spartan-ng/helm/dropdown-menu';
import { HlmTableImports } from '@spartan-ng/helm/table';
import { catchError, distinctUntilChanged, map, of, switchMap } from 'rxjs';
import { ApiService } from '../core/api.service';
import { formatDate } from '../core/dates';
import { FilterChip, FilterChipConfig } from '../core/filter-chip';
import { ColumnsMenu, ListEmpty, ListPager, ListSearch, SortHeader } from '../core/list-chrome';
import { ListControllerColumn, createListController } from '../core/list-controller';
import { CitationTableItem, CitationTableResult } from '../core/models';
import { SessionService } from '../core/session.service';
import { CitationFilterKind, CitationSortKey, citationQuerySpec } from './citations-query';

/** How many citations a page of the list holds. */
export const citationsPageSize = 50;

/** Where the columns a reader chose are kept between visits, in this browser. */
export const citationsColumnsKey = 'kapwa.citations.columns';

type ColumnKey = 'locator' | 'date' | 'names' | 'unlinked' | 'images' | 'added';

const columns: ListControllerColumn<ColumnKey, CitationSortKey>[] = [
  { key: 'locator', label: 'Where', sort: 'locator' },
  { key: 'date', label: 'Date', sort: 'date' },
  { key: 'names', label: 'Names', sort: 'names' },
  { key: 'unlinked', label: 'Unlinked', sort: 'unlinked', numeric: true },
  { key: 'images', label: 'Images', sort: 'images', numeric: true },
  { key: 'added', label: 'Added', sort: 'added' },
];

const defaultColumns: readonly ColumnKey[] = ['locator', 'date', 'names', 'unlinked'];
const filterKinds: CitationFilterKind[] = ['source', 'repository', 'date', 'unlinked', 'images'];

const filterConfigs: Record<CitationFilterKind, FilterChipConfig> = {
  source: {
    title: 'Source',
    pick: {
      findPlaceholder: 'Find a source',
      listAriaLabel: 'Sources',
      loadingText: 'Loading sources…',
      emptyText: 'No source matches.',
      pluralUnit: 'sources',
    },
  },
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
    title: 'Record date',
    year: {
      unknownText: 'Citations with no record date.',
      rangeNote: 'Uses the source date when the citation has none.',
    },
  },
  unlinked: {
    title: 'Unlinked names',
    presence: { hasText: 'Citations with at least one unlinked name.', noneText: 'Citations with no unlinked names.' },
  },
  images: {
    title: 'Images',
    presence: { hasText: 'Citations with at least one image.', noneText: 'Citations with no images.' },
  },
};

type Loaded = { result: CitationTableResult; failed: false } | { result: null; failed: true };

/**
 * The citations in the tree as a table: searched by source title, locator or visible names, filtered by source,
 * repository, record date, unlinked names and images, sorted by any column, and paged.
 */
@Component({
  imports: [
    ColumnsMenu,
    DatePipe,
    FilterChip,
    HlmAlert,
    HlmBadge,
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
      <h1 class="text-2xl font-semibold">Citations</h1>
      @if (session.canEdit()) {
        <a hlmBtn routerLink="/citations/new"><ng-icon name="lucidePlus" />New citation</a>
      }
    </header>

    <div class="flex flex-col gap-2.5">
      <div role="toolbar" aria-label="Search and filter citations" class="flex flex-wrap items-center gap-2">
        <app-list-search
          inputId="citations-search"
          placeholder="Search citations…"
          ariaLabel="Search citations by source title, locator or name"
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
      <div hlmAlert variant="destructive" class="mt-4">Could not load the citations. Try again.</div>
    } @else if (state?.result; as list) {
      @if (list.total === 0) {
        <app-list-empty [narrowed]="ctrl.narrowed()" plural="citations" (reset)="ctrl.reset()" />
      } @else {
        <div hlmTableContainer class="citations mt-4 rounded-md border">
          <table hlmTable>
            <thead hlmTHead>
              <tr hlmTr>
                <th hlmTh scope="col" [attr.aria-sort]="ctrl.ariaSort('source')">
                  <app-sort-header label="Source" [active]="q.sort === 'source'" [dir]="q.dir" (sorted)="ctrl.sortBy('source')" />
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
              @for (citation of list.results; track citation.id) {
                <tr hlmTr>
                  <td hlmTd class="whitespace-normal">
                    <a class="font-medium no-underline hover:underline" [routerLink]="['/citations', citation.id]">{{ citation.untrusted.sourceTitle }}</a>
                    @if (citation.isPrivate) {
                      <span hlmBadge variant="secondary" class="ms-2">Private</span>
                    }
                  </td>
                  @for (column of ctrl.shownColumns(); track column.key) {
                    <td hlmTd [class.text-end]="column.numeric" [class.tabular-nums]="column.numeric" [class.whitespace-normal]="column.key === 'locator' || column.key === 'names'">
                      @switch (column.key) {
                        @case ('locator') {
                          <span [class.text-muted-foreground]="!citation.untrusted.locator?.trim()">{{ citation.untrusted.locator?.trim() || '—' }}</span>
                        }
                        @case ('date') {
                          <span class="whitespace-nowrap" [class.text-muted-foreground]="!citation.date">{{ citation.date ? formatDate(citation.date.normalized) : '—' }}</span>
                        }
                        @case ('names') {
                          @if (citation.untrusted.names.length > 0) {
                            <span>{{ namesText(citation) }}</span>
                          } @else {
                            <span class="text-muted-foreground">—</span>
                          }
                        }
                        @case ('unlinked') {
                          <span [class]="citation.unlinkedCount > 0 ? 'text-warning-foreground' : 'text-muted-foreground'">{{ citation.unlinkedCount }}</span>
                        }
                        @case ('images') {
                          <span [class.text-muted-foreground]="!citation.imageCount">{{ citation.imageCount ?? '—' }}</span>
                        }
                        @case ('added') {
                          <span class="text-muted-foreground whitespace-nowrap">{{ citation.addedAt | date: 'mediumDate' }}</span>
                        }
                      }
                    </td>
                  }
                </tr>
              }
            </tbody>
          </table>
        </div>
        <app-list-pager [page]="list.page" [pageSize]="list.pageSize" [total]="list.total" singular="citation" plural="citations" (pageChange)="ctrl.goToPage($event)" />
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
export class CitationsPage {
  protected readonly session = inject(SessionService);
  private readonly api = inject(ApiService);

  protected readonly filterConfigs = filterConfigs;
  protected readonly formatDate = formatDate;

  protected readonly ctrl = createListController<CitationSortKey, CitationFilterKind, ColumnKey>({
    spec: citationQuerySpec,
    filterKinds,
    columns,
    defaultColumns,
    columnsStorageKey: citationsColumnsKey,
    pageSize: citationsPageSize,
    loadPickOptions: (kind, params) => {
      const call = kind === 'source' ? this.api.citationSources(params) : this.api.citationRepositories(params);
      return call.pipe(map((r) => r.options.map((o) => ({ value: o.id, label: o.untrusted.label, count: o.count }))));
    },
  });

  protected readonly loaded = toSignal(
    toObservable(this.ctrl.requestParams).pipe(
      distinctUntilChanged((a, b) => JSON.stringify(a) === JSON.stringify(b)),
      switchMap((params) =>
        this.api.listCitations(params).pipe(
          map((result): Loaded => ({ result, failed: false })),
          catchError(() => of<Loaded>({ result: null, failed: true })),
        ),
      ),
    ),
  );

  constructor() {
    effect(() => {
      const rows = this.loaded()?.result?.results ?? [];
      if (rows.length > 0) {
        untracked(() => this.ctrl.rememberLabels(rows.map((r) => [r.sourceId, r.untrusted.sourceTitle] as [string, string])));
      }
    });
  }

  protected namesText(citation: CitationTableItem): string {
    const shown = citation.untrusted.names;
    const more = citation.nameCount - shown.length;
    return more > 0 ? `${shown.join(', ')} +${more}` : shown.join(', ');
  }
}
