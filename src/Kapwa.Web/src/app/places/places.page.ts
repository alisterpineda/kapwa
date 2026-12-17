import { DatePipe } from '@angular/common';
import { Component, effect, inject, untracked } from '@angular/core';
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
import { PlaceTableResult } from '../core/models';
import { SessionService } from '../core/session.service';
import { openEditDialog } from '../edit/open-dialog';
import { PlaceDialog } from './place-dialog';

export const placesPageSize = 50;
export const placesColumnsKey = 'kapwa.places.columns';

type SortKey = 'name' | 'parent' | 'facts' | 'people' | 'children' | 'added';
type FilterKind = 'parent' | 'facts' | 'children';
type ColumnKey = 'parent' | 'facts' | 'people' | 'children' | 'added';

const querySpec: ListQuerySpec<SortKey, FilterKind> = {
  sorts: ['name', 'parent', 'facts', 'people', 'children', 'added'],
  defaultSort: 'added',
  defaultDir: 'desc',
  filters: {
    parent: 'pick',
    facts: 'presence',
    children: 'presence',
  },
};

const columns: ListControllerColumn<ColumnKey, SortKey>[] = [
  { key: 'parent', label: 'In', sort: 'parent' },
  { key: 'facts', label: 'Facts', sort: 'facts', numeric: true },
  { key: 'people', label: 'People', sort: 'people', numeric: true },
  { key: 'children', label: 'Places within', sort: 'children', numeric: true },
  { key: 'added', label: 'Added', sort: 'added' },
];

const defaultColumns: readonly ColumnKey[] = ['parent', 'facts', 'people', 'children'];
const filterKinds: FilterKind[] = ['parent', 'facts', 'children'];

const filterConfigs: Record<FilterKind, FilterChipConfig> = {
  parent: {
    title: 'In',
    pick: {
      findPlaceholder: 'Find a place',
      listAriaLabel: 'Parent places',
      loadingText: 'Loading places…',
      emptyText: 'No place matches.',
      pluralUnit: 'places',
    },
  },
  facts: {
    title: 'Facts',
    presence: { hasText: 'Places with at least one fact.', noneText: 'Places with no facts.' },
  },
  children: {
    title: 'Places within',
    presence: { hasText: 'Places with child places.', noneText: 'Places with no child places.' },
  },
};

type Loaded = { result: PlaceTableResult; failed: false } | { result: null; failed: true };

/** Lists the places in the tree as a filterable, sortable, paged table. */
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
      <h1 class="text-2xl font-semibold">Places</h1>
      @if (session.canEdit()) {
        <button hlmBtn type="button" (click)="create()"><ng-icon name="lucidePlus" />New place</button>
      }
    </header>

    <div class="flex flex-col gap-2.5">
      <div role="toolbar" aria-label="Search and filter places" class="flex flex-wrap items-center gap-2">
        <app-list-search
          inputId="places-search"
          placeholder="Search places…"
          ariaLabel="Search places by name"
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
      <div hlmAlert variant="destructive" class="mt-4">Could not load the places. Try again.</div>
    } @else if (state?.result; as list) {
      @if (list.total === 0) {
        <app-list-empty [narrowed]="ctrl.narrowed()" plural="places" (reset)="ctrl.reset()" />
      } @else {
        <div hlmTableContainer class="places mt-4 rounded-md border">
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
              @for (place of list.results; track place.id) {
                <tr hlmTr>
                  <td hlmTd class="whitespace-normal">
                    <a class="font-medium no-underline hover:underline" [routerLink]="['/places', place.id]">{{ place.untrusted.name }}</a>
                    @if (place.untrusted.writtenAs; as alt) {
                      <span class="also-written text-muted-foreground ml-2 text-sm">also written {{ alt }}</span>
                    }
                  </td>
                  @for (column of ctrl.shownColumns(); track column.key) {
                    <td hlmTd [class.text-end]="column.numeric" [class.tabular-nums]="column.numeric" [class.whitespace-normal]="column.key === 'parent'">
                      @switch (column.key) {
                        @case ('parent') {
                          <span class="text-muted-foreground">{{ place.untrusted.parentPath ?? '—' }}</span>
                        }
                        @case ('facts') {
                          <span [class.text-muted-foreground]="!place.factCount">{{ place.factCount }}</span>
                        }
                        @case ('people') {
                          <span [class.text-muted-foreground]="!place.personCount">{{ place.personCount }}</span>
                        }
                        @case ('children') {
                          <span [class.text-muted-foreground]="!place.childCount">{{ place.childCount }}</span>
                        }
                        @case ('added') {
                          <span class="text-muted-foreground whitespace-nowrap">{{ place.addedAt | date: 'mediumDate' }}</span>
                        }
                      }
                    </td>
                  }
                </tr>
              }
            </tbody>
          </table>
        </div>
        <app-list-pager [page]="list.page" [pageSize]="list.pageSize" [total]="list.total" singular="place" plural="places" (pageChange)="ctrl.goToPage($event)" />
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
export class PlacesPage {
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
    columnsStorageKey: placesColumnsKey,
    pageSize: placesPageSize,
    loadPickOptions: (_kind, params) =>
      this.api.placeParents(params).pipe(map((r) => r.options.map((o) => ({ value: o.id, label: o.untrusted.label, count: o.count })))),
  });

  protected readonly loaded = toSignal(
    toObservable(this.ctrl.requestParams).pipe(
      distinctUntilChanged((a, b) => JSON.stringify(a) === JSON.stringify(b)),
      switchMap((params) =>
        this.api.listPlaces(params).pipe(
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
        untracked(() => this.ctrl.rememberLabels(rows.map((r) => [r.id, r.untrusted.name] as [string, string])));
      }
    });
  }

  protected create(): void {
    openEditDialog<string>(this.dialogs, PlaceDialog, {}, (id) => void this.router.navigate(['/places', id]));
  }
}
