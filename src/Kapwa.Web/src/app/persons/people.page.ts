import { DatePipe } from '@angular/common';
import { Component, computed, inject } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideListFilter, lucidePlus, lucideX } from '@ng-icons/lucide';
import { HlmAlert } from '@spartan-ng/helm/alert';
import { HlmAvatarImports } from '@spartan-ng/helm/avatar';
import { HlmBadge } from '@spartan-ng/helm/badge';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmDropdownMenuImports } from '@spartan-ng/helm/dropdown-menu';
import { HlmTableImports } from '@spartan-ng/helm/table';
import { catchError, distinctUntilChanged, map, of, switchMap } from 'rxjs';
import { ApiService, photoUrl } from '../core/api.service';
import { FacetFilter, FacetOption } from '../core/facet-filter';
import { FilterChip, FilterChipConfig } from '../core/filter-chip';
import { lifeBasisLabel, sexWord, unnamedPersonName } from '../core/labels';
import { ColumnsMenu, ListEmpty, ListPager, ListSearch, SortHeader } from '../core/list-chrome';
import { ListControllerColumn, createListController } from '../core/list-controller';
import { ListQuerySpec } from '../core/list-query';
import { LifeYearView, PersonListItem, PersonListResult } from '../core/models';
import { SessionService } from '../core/session.service';
import { FilterKind, SortKey, sexValues, sortKeys, statusValues } from './people-query';
import { PersonNameCell } from './person-name-cell';

/** How many people a page of the list holds. */
export const peoplePageSize = 50;

/** Where the columns a reader chose are kept between visits, in this browser. */
export const peopleColumnsKey = 'kapwa.people.columns';

type ColumnKey = 'sex' | 'status' | 'basis' | 'born' | 'died' | 'citations' | 'unsourced' | 'parents' | 'added';

const fullSpec: ListQuerySpec<SortKey, FilterKind> = {
  sorts: sortKeys,
  defaultSort: 'added',
  defaultDir: 'desc',
  facets: { sex: sexValues, status: statusValues },
  filters: {
    surname: 'pick',
    born: 'year',
    died: 'year',
    unsourced: 'presence',
    parents: 'presence',
    citations: 'presence',
  },
};

const readerSpec: ListQuerySpec<SortKey, FilterKind> = {
  ...fullSpec,
  sorts: sortKeys.filter((s) => s !== 'status'),
  facets: { sex: sexValues },
};

const defaultColumns: readonly ColumnKey[] = ['sex', 'status', 'basis'];
const statusOptionLabels: Record<string, string> = { living: 'Living', deceased: 'Deceased' };
const filterKinds: FilterKind[] = ['surname', 'born', 'died', 'unsourced', 'parents', 'citations'];

const filterConfigs: Record<FilterKind, FilterChipConfig> = {
  surname: {
    title: 'Surname',
    pick: {
      findPlaceholder: 'Find a surname',
      listAriaLabel: 'Surnames',
      loadingText: 'Loading surnames…',
      emptyText: 'No surname matches.',
      pluralUnit: 'surnames',
      hintText: 'Surnames recorded as name parts.',
      caseInsensitive: true,
    },
  },
  born: {
    title: 'Born',
    year: {
      unknownText: 'People with no birth or baptism year.',
      rangeNote: 'A baptism counts when there is no birth.',
    },
  },
  died: {
    title: 'Died',
    year: {
      unknownText: 'People with no death or burial year.',
      rangeNote: 'A burial counts when there is no death.',
    },
  },
  unsourced: {
    title: 'Unsourced facts',
    presence: { hasText: 'People with at least one.', noneText: 'People with none.' },
  },
  parents: {
    title: 'Parents',
    presence: { hasText: 'People with at least one.', noneText: 'People with none.' },
  },
  citations: {
    title: 'Citations',
    presence: { hasText: 'People with at least one.', noneText: 'People with none.' },
  },
};

type Loaded = { result: PersonListResult; failed: false } | { result: null; failed: true };

/**
 * The people in the tree as a table: searched by name, filtered by sex, life status and the criteria added with Add
 * filter, sorted by any column's header, and paged.
 */
@Component({
  imports: [
    ColumnsMenu,
    DatePipe,
    FacetFilter,
    FilterChip,
    HlmAlert,
    HlmAvatarImports,
    HlmBadge,
    HlmButton,
    HlmDropdownMenuImports,
    HlmTableImports,
    ListEmpty,
    ListPager,
    ListSearch,
    NgIcon,
    PersonNameCell,
    RouterLink,
    SortHeader,
  ],
  providers: [provideIcons({ lucideListFilter, lucidePlus, lucideX })],
  template: `
    @let q = ctrl.query();
    <header class="mb-4 flex items-center justify-between gap-2">
      <h1 class="text-2xl font-semibold">People</h1>
      @if (session.canEdit()) {
        <a hlmBtn routerLink="/persons/new"><ng-icon name="lucidePlus" />New person</a>
      }
    </header>

    <div class="flex flex-col gap-2.5">
      <div role="toolbar" aria-label="Search and filter people" class="flex flex-wrap items-center gap-2">
        <app-list-search
          inputId="people-search"
          placeholder="Search by name…"
          ariaLabel="Search people by name"
          [value]="ctrl.searchText()"
          (valueChange)="ctrl.typed($event)"
          (apply)="ctrl.applySearch()"
          (clear)="ctrl.clearSearch()"
        />
        <app-facet-filter label="Sex" [options]="sexOptions()" [picked]="q.facets['sex'] ?? []" (pickedChange)="ctrl.setFacet('sex', $event)" />
        @if (session.canEdit()) {
          <app-facet-filter label="Status" [options]="statusOptions()" [picked]="q.facets['status'] ?? []" (pickedChange)="ctrl.setFacet('status', $event)" />
        }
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
      <div hlmAlert variant="destructive" class="mt-4">Could not load the people. Try again.</div>
    } @else if (state?.result; as list) {
      @if (list.total === 0) {
        <app-list-empty [narrowed]="ctrl.narrowed()" plural="people" (reset)="ctrl.reset()" />
      } @else {
        <div hlmTableContainer class="people mt-4 rounded-md border">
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
              @for (person of list.results; track person.id) {
                <tr hlmTr>
                  <td hlmTd>
                    <div class="flex items-center gap-3">
                      <span hlmAvatar aria-hidden="true">
                        @if (person.photoKey; as key) {
                          <img hlmAvatarImage [src]="photoUrl(person.id, key)" alt="" />
                        }
                        <span hlmAvatarFallback class="text-xs font-medium">{{ initials(person) }}</span>
                      </span>
                      <app-person-name-cell [person]="person" />
                    </div>
                  </td>
                  @for (column of ctrl.shownColumns(); track column.key) {
                    <td hlmTd [class.text-end]="column.numeric" [class.tabular-nums]="column.numeric">
                      @switch (column.key) {
                        @case ('sex') {
                          <span [class.text-muted-foreground]="person.sex === 'unknown'">{{ sexWord(person.sex) }}</span>
                        }
                        @case ('status') {
                          @if (person.lifeStatus; as status) {
                            @if (status.status === 'living') {
                              <span hlmBadge variant="outline"><span class="size-1.5 rounded-full bg-emerald-500" aria-hidden="true"></span>Living</span>
                            } @else {
                              <span hlmBadge variant="secondary"><span class="bg-muted-foreground size-1.5 rounded-full" aria-hidden="true"></span>Deceased</span>
                            }
                          }
                        }
                        @case ('basis') {
                          <span class="text-muted-foreground">{{ person.lifeStatus ? lifeBasisLabel(person.lifeStatus) : '' }}</span>
                        }
                        @case ('born') {
                          <span [class.text-muted-foreground]="person.born?.fact !== 'birth'">{{ yearText(person.born) }}</span>
                        }
                        @case ('died') {
                          <span [class.text-muted-foreground]="person.died?.fact !== 'death'">{{ yearText(person.died) }}</span>
                        }
                        @case ('citations') {
                          <span [class.text-muted-foreground]="!person.citations">{{ person.citations ?? '—' }}</span>
                        }
                        @case ('unsourced') {
                          <span [class]="person.unsourcedFacts ? 'text-warning-foreground' : 'text-muted-foreground'">{{ person.unsourcedFacts ?? '—' }}</span>
                        }
                        @case ('parents') {
                          <span [class.text-muted-foreground]="!person.parents">{{ person.parents ?? '—' }}</span>
                        }
                        @case ('added') {
                          <span class="text-muted-foreground whitespace-nowrap">{{ person.addedAt | date: 'mediumDate' }}</span>
                        }
                      }
                    </td>
                  }
                </tr>
              }
            </tbody>
          </table>
        </div>
        <app-list-pager [page]="list.page" [pageSize]="list.pageSize" [total]="list.total" singular="person" plural="people" (pageChange)="ctrl.goToPage($event)" />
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
export class PeoplePage {
  protected readonly session = inject(SessionService);
  private readonly api = inject(ApiService);

  protected readonly sexWord = sexWord;
  protected readonly lifeBasisLabel = lifeBasisLabel;
  protected readonly filterConfigs = filterConfigs;

  private readonly columns: ListControllerColumn<ColumnKey, SortKey>[] = [
    { key: 'sex', label: 'Sex', sort: 'sex' },
    { key: 'status', label: 'Status', sort: 'status', visible: () => this.session.canEdit() },
    { key: 'basis', label: 'Based on', sort: null, visible: () => this.session.canEdit() },
    { key: 'born', label: 'Born', sort: 'born' },
    { key: 'died', label: 'Died', sort: 'died' },
    { key: 'citations', label: 'Citations', sort: 'citations', numeric: true },
    { key: 'unsourced', label: 'Unsourced facts', sort: 'unsourced', numeric: true },
    { key: 'parents', label: 'Parents', sort: 'parents', numeric: true },
    { key: 'added', label: 'Added', sort: 'added' },
  ];

  protected readonly ctrl = createListController<SortKey, FilterKind, ColumnKey>({
    spec: computed(() => (this.session.canEdit() ? fullSpec : readerSpec)),
    writeSpec: fullSpec,
    filterKinds,
    columns: this.columns,
    defaultColumns,
    columnsStorageKey: peopleColumnsKey,
    pageSize: peoplePageSize,
    loadPickOptions: (_kind, params) =>
      this.api.personSurnames(params).pipe(map((r) => r.surnames.map((s) => ({ value: s.untrusted.surname, label: s.untrusted.surname, count: s.count })))),
  });

  protected readonly loaded = toSignal(
    toObservable(this.ctrl.requestParams).pipe(
      distinctUntilChanged((a, b) => JSON.stringify(a) === JSON.stringify(b)),
      switchMap((params) =>
        this.api.listPersons(params).pipe(
          map((result): Loaded => ({ result, failed: false })),
          catchError(() => of<Loaded>({ result: null, failed: true })),
        ),
      ),
    ),
  );

  private readonly facets = computed(() => this.loaded()?.result?.facets ?? null);
  protected readonly sexOptions = computed<FacetOption[]>(() =>
    sexValues.map((value) => ({ value, label: sexWord(value), count: this.facets()?.sex[value] ?? null })),
  );
  protected readonly statusOptions = computed<FacetOption[]>(() =>
    statusValues.map((value) => ({ value, label: statusOptionLabels[value], count: this.facets()?.status?.[value] ?? null })),
  );

  protected readonly photoUrl = photoUrl;

  protected initials(person: PersonListItem): string {
    const words = (person.untrusted.nameAsWritten ?? unnamedPersonName).split(/\s+/).filter((w) => /\p{L}/u.test(w));
    if (person.untrusted.nameAsWritten === null || words.length === 0) {
      return '?';
    }
    const letter = (word: string) => word.match(/\p{L}/u)![0].toUpperCase();
    return words.length === 1 ? letter(words[0]) : letter(words[0]) + letter(words[words.length - 1]);
  }

  protected yearText(year: LifeYearView | null): string {
    if (!year) {
      return '—';
    }
    return year.fact === 'baptism' ? `bapt. ${year.year}` : year.fact === 'burial' ? `bur. ${year.year}` : String(year.year);
  }
}
