import { DatePipe } from '@angular/common';
import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { NgIcon, provideIcons } from '@ng-icons/core';
import {
  lucideArrowDown,
  lucideArrowUp,
  lucideChevronLeft,
  lucideChevronRight,
  lucideChevronsUpDown,
  lucideListFilter,
  lucidePlus,
  lucideSearch,
  lucideSearchX,
  lucideSettings2,
  lucideX,
} from '@ng-icons/lucide';
import { HlmAvatarImports } from '@spartan-ng/helm/avatar';
import { HlmBadge } from '@spartan-ng/helm/badge';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmDropdownMenuImports } from '@spartan-ng/helm/dropdown-menu';
import { HlmEmptyImports } from '@spartan-ng/helm/empty';
import { HlmInputGroupImports } from '@spartan-ng/helm/input-group';
import { HlmTableImports } from '@spartan-ng/helm/table';
import { catchError, debounceTime, distinctUntilChanged, map, of, switchMap } from 'rxjs';
import { ApiService } from '../core/api.service';
import { lifeBasisLabel, sexWord, unnamedPersonName } from '../core/labels';
import { LifeYearView, PersonListItem, PersonListResult } from '../core/models';
import { readPreference, writePreference } from '../core/preferences';
import { SessionService } from '../core/session.service';
import { FacetFilter, FacetOption } from './facet-filter';
import { FilterChip, filterTitles, newFilter } from './filter-chip';
import {
  FilterKind,
  PeopleFilter,
  PeopleQuery,
  SortKey,
  filterKey,
  isFilled,
  isNarrowed,
  parsePeopleQuery,
  peopleQueryParams,
  sexValues,
  statusValues,
} from './people-query';
import { PersonNameCell } from './person-name-cell';
import { HlmAlert } from '@spartan-ng/helm/alert';

/** How many people a page of the list holds. */
export const peoplePageSize = 50;

/** Where the columns a reader chose are kept between visits, in this browser. */
export const peopleColumnsKey = 'kapwa.people.columns';

type ColumnKey = 'sex' | 'status' | 'basis' | 'born' | 'died' | 'citations' | 'unsourced' | 'parents' | 'added';

interface Column {
  key: ColumnKey;
  label: string;
  /** What a click on the column's header sorts by; null for a column that does not sort. */
  sort: SortKey | null;
  numeric?: boolean;
  /** Only editors and admins read whether a person is living, and what that rests on. */
  editorsOnly?: boolean;
}

const columns: Column[] = [
  { key: 'sex', label: 'Sex', sort: 'sex' },
  { key: 'status', label: 'Status', sort: 'status', editorsOnly: true },
  { key: 'basis', label: 'Based on', sort: null, editorsOnly: true },
  { key: 'born', label: 'Born', sort: 'born' },
  { key: 'died', label: 'Died', sort: 'died' },
  { key: 'citations', label: 'Citations', sort: 'citations', numeric: true },
  { key: 'unsourced', label: 'Unsourced facts', sort: 'unsourced', numeric: true },
  { key: 'parents', label: 'Parents', sort: 'parents', numeric: true },
  { key: 'added', label: 'Added', sort: 'added' },
];

const defaultColumns: ColumnKey[] = ['sex', 'status', 'basis'];

const statusOptionLabels: Record<string, string> = { living: 'Living', deceased: 'Deceased' };
const filterKinds: FilterKind[] = ['surname', 'born', 'died', 'unsourced', 'parents', 'citations'];

/** What the list request gives: the page and counts, or that it failed. */
type Loaded = { result: PersonListResult; failed: false } | { result: null; failed: true };

/**
 * The people in the tree as a table: searched by name, filtered by sex, life status and the criteria added with Add
 * filter, sorted by any column's header, and paged. The address holds all of that, so the list can be linked to and
 * comes back on reload; which columns show is kept in this browser.
 */
@Component({
  imports: [HlmAlert, 
    DatePipe,
    FacetFilter,
    FilterChip,
    HlmAvatarImports,
    HlmBadge,
    HlmButton,
    HlmDropdownMenuImports,
    HlmEmptyImports,
    HlmInputGroupImports,
    HlmTableImports,
    NgIcon,
    PersonNameCell,
    RouterLink,
  ],
  providers: [
    provideIcons({
      lucideArrowDown,
      lucideArrowUp,
      lucideChevronLeft,
      lucideChevronRight,
      lucideChevronsUpDown,
      lucideListFilter,
      lucidePlus,
      lucideSearch,
      lucideSearchX,
      lucideSettings2,
      lucideX,
    }),
  ],
  template: `
    @let q = query();
    <header class="mb-4 flex items-center justify-between gap-2">
      <h1 class="text-2xl font-semibold">People</h1>
      @if (session.canEdit()) {
        <a hlmBtn routerLink="/persons/new"><ng-icon name="lucidePlus" />New person</a>
      }
    </header>

    <div class="flex flex-col gap-2.5">
      <div role="toolbar" aria-label="Search and filter people" class="flex flex-wrap items-center gap-2">
        <hlm-input-group class="w-full sm:w-64">
          <input
            hlmInputGroupInput
            id="people-search"
            type="search"
            placeholder="Search by name…"
            aria-label="Search people by name"
            [value]="searchText()"
            (input)="typed($any($event.target).value)"
            (keydown.enter)="applySearch()"
          />
          <hlm-input-group-addon>
            <ng-icon name="lucideSearch" />
          </hlm-input-group-addon>
          @if (searchText() !== '') {
            <hlm-input-group-addon align="inline-end">
              <button hlmInputGroupButton size="icon-xs" aria-label="Clear search" (click)="clearSearch()">
                <ng-icon name="lucideX" />
              </button>
            </hlm-input-group-addon>
          }
        </hlm-input-group>
        <app-facet-filter label="Sex" [options]="sexOptions()" [picked]="q.sex" (pickedChange)="setFacet('sex', $event)" />
        @if (session.canEdit()) {
          <app-facet-filter label="Status" [options]="statusOptions()" [picked]="q.status" (pickedChange)="setFacet('status', $event)" />
        }
        @if (addable().length > 0) {
          <button hlmBtn variant="outline" size="sm" type="button" [hlmDropdownMenuTrigger]="addMenu" align="start">
            <ng-icon name="lucideListFilter" />Filter
          </button>
        }
        @if (narrowed()) {
          <button hlmBtn variant="ghost" size="sm" type="button" (click)="reset()">Reset<ng-icon name="lucideX" /></button>
        }
        <button hlmBtn variant="outline" size="sm" type="button" class="ms-auto" [hlmDropdownMenuTrigger]="columnsMenu" align="end">
          <ng-icon name="lucideSettings2" />Columns
        </button>
      </div>
      @if (chips().length > 0) {
        <ul class="flex flex-wrap gap-2" aria-label="Filters">
          @for (chip of chips(); track chip.key) {
            <li
              appFilterChip
              [filter]="chip.filter"
              [surnameOptions]="surnameOptions()"
              [open]="openFilter() === chip.key"
              [find]="openFilter() === chip.key ? surnameFind() : ''"
              (openChange)="openFilter.set($event ? chip.key : null); surnameFind.set('')"
              (findChange)="surnameFind.set($event)"
              (changed)="changeFilter(chip.key, $event)"
              (removed)="removeFilter(chip.key)"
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
        @if (narrowed()) {
          <hlm-empty class="mt-4 border">
            <hlm-empty-header>
              <hlm-empty-media variant="icon"><ng-icon name="lucideSearchX" /></hlm-empty-media>
              <div hlmEmptyTitle>No people match</div>
              <p hlmEmptyDescription>Try a shorter search or fewer filters.</p>
            </hlm-empty-header>
            <hlm-empty-content>
              <button hlmBtn variant="outline" size="sm" type="button" (click)="reset()">Clear search and filters</button>
            </hlm-empty-content>
          </hlm-empty>
        } @else {
          <p class="text-muted-foreground mt-4">No people yet.</p>
        }
      } @else {
        <div hlmTableContainer class="people mt-4 rounded-md border">
          <table hlmTable>
            <thead hlmTHead>
              <tr hlmTr>
                <th hlmTh scope="col" [attr.aria-sort]="ariaSort('name')">
                  <button hlmBtn variant="ghost" size="sm" type="button" class="-ms-2.5 h-8 px-2.5" (click)="sortBy('name')">
                    Name<ng-icon [name]="sortIcon('name')" [class.text-muted-foreground]="q.sort !== 'name'" />
                  </button>
                </th>
                @for (column of shownColumns(); track column.key) {
                  <th hlmTh scope="col" [attr.aria-sort]="column.sort ? ariaSort(column.sort) : null" [class.text-end]="column.numeric">
                    @if (column.sort; as sort) {
                      <button
                        hlmBtn
                        variant="ghost"
                        size="sm"
                        type="button"
                        class="h-8 px-2.5"
                        [class]="column.numeric ? '-me-2.5' : '-ms-2.5'"
                        (click)="sortBy(sort)"
                      >
                        {{ column.label }}<ng-icon [name]="sortIcon(sort)" [class.text-muted-foreground]="q.sort !== sort" />
                      </button>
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
                        <span hlmAvatarFallback class="text-xs font-medium">{{ initials(person) }}</span>
                      </span>
                      <app-person-name-cell [person]="person" />
                    </div>
                  </td>
                  @for (column of shownColumns(); track column.key) {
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
        <div class="text-muted-foreground mt-2 flex items-center justify-between gap-2 text-sm">
          <p class="range">{{ rangeText(list) }}</p>
          @if (list.total > list.pageSize) {
            <div class="flex items-center gap-2">
              <button hlmBtn variant="outline" size="icon-sm" type="button" aria-label="Previous page" [disabled]="list.page <= 1" (click)="goToPage(list.page - 1)">
                <ng-icon name="lucideChevronLeft" />
              </button>
              <button
                hlmBtn
                variant="outline"
                size="icon-sm"
                type="button"
                aria-label="Next page"
                [disabled]="list.page * list.pageSize >= list.total"
                (click)="goToPage(list.page + 1)"
              >
                <ng-icon name="lucideChevronRight" />
              </button>
            </div>
          }
        </div>
      }
    }

    <ng-template #addMenu>
      <hlm-dropdown-menu class="min-w-48">
        <div hlmDropdownMenuLabel class="text-muted-foreground text-xs font-normal">Filter by</div>
        @for (kind of addable(); track kind) {
          <button hlmDropdownMenuItem type="button" (triggered)="addFilter(kind)">{{ filterTitles[kind] }}</button>
        }
      </hlm-dropdown-menu>
    </ng-template>

    <ng-template #columnsMenu>
      <hlm-dropdown-menu class="min-w-52">
        <div hlmDropdownMenuLabel class="text-muted-foreground text-xs font-normal">Shown columns</div>
        @for (column of availableColumns(); track column.key) {
          <button hlmDropdownMenuCheckbox type="button" keepOpen [checked]="isShown(column.key)" (triggered)="toggleColumn(column.key)">
            <hlm-dropdown-menu-checkbox-indicator />
            {{ column.label }}
          </button>
        }
        <div hlmDropdownMenuSeparator></div>
        <button hlmDropdownMenuItem type="button" (triggered)="resetColumns()">Reset to default</button>
      </hlm-dropdown-menu>
    </ng-template>
  `,
})
export class PeoplePage {
  protected readonly session = inject(SessionService);
  private readonly api = inject(ApiService);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);

  protected readonly sexWord = sexWord;
  protected readonly lifeBasisLabel = lifeBasisLabel;
  protected readonly filterTitles = filterTitles;

  /** What the address asks for. */
  protected readonly query = toSignal(this.route.queryParamMap.pipe(map((params) => parsePeopleQuery(params, this.session.canEdit()))), {
    initialValue: parsePeopleQuery(this.route.snapshot.queryParamMap, this.session.canEdit()),
  });

  /** Filters added here that are not filled in yet, so not in the address. */
  private readonly pending = signal<PeopleFilter[]>([]);
  /** The key of the filter whose editor is open. */
  protected readonly openFilter = signal<string | null>(null);

  protected readonly chips = computed(() => {
    const inAddress = this.query().filters;
    const keys = new Set(inAddress.map(filterKey));
    return [...inAddress, ...this.pending().filter((f) => !keys.has(filterKey(f)))].map((filter) => ({ key: filterKey(filter), filter }));
  });

  /** The criteria Add filter offers: each one not added yet, and a surname filter while there is no second one. */
  protected readonly addable = computed(() => {
    const kinds = this.chips().map((c) => c.filter.kind);
    return filterKinds.filter((k) => (k === 'surname' ? kinds.filter((x) => x === 'surname').length < 2 : !kinds.includes(k)));
  });

  protected readonly narrowed = computed(() => isNarrowed(this.query()) || this.pending().length > 0 || this.searchText().trim() !== '');

  /** The search box's text, which goes to the address a moment after typing stops, or on Enter. */
  protected readonly searchText = signal(this.query().q);
  private searchTimer: ReturnType<typeof setTimeout> | undefined;

  private readonly request = computed(() => ({ ...peopleQueryParams(this.query()), pageSize: String(peoplePageSize) }));

  protected readonly loaded = toSignal(
    toObservable(this.request).pipe(
      distinctUntilChanged((a, b) => JSON.stringify(a) === JSON.stringify(b)),
      switchMap((params) =>
        this.api.listPersons(params).pipe(
          map((result): Loaded => ({ result, failed: false })),
          catchError(() => of<Loaded>({ result: null, failed: true })),
        ),
      ),
    ),
  );

  /** The last counts the list gave, kept while a new page loads so the filters do not flicker. */
  private readonly facets = computed(() => this.loaded()?.result?.facets ?? null);

  protected readonly sexOptions = computed<FacetOption[]>(() =>
    sexValues.map((value) => ({ value, label: sexWord(value), count: this.facets()?.sex[value] ?? null })),
  );
  protected readonly statusOptions = computed<FacetOption[]>(() =>
    statusValues.map((value) => ({ value, label: statusOptionLabels[value], count: this.facets()?.status?.[value] ?? null })),
  );
  /** What the open surname filter's find box holds. */
  protected readonly surnameFind = signal('');

  /**
   * The surnames the open surname filter can pick from, under every other filter, as its find box narrows them; asked
   * for only while a surname filter's editor is open, and null until they come.
   */
  protected readonly surnameOptions = toSignal(
    toObservable(
      computed(() => {
        if (!this.openFilter()?.startsWith('surname')) {
          return null;
        }
        const { surname: _keep, 'surname.not': _leave, page: _page, sort: _sort, dir: _dir, ...others } = peopleQueryParams(this.query());
        const find = this.surnameFind().trim();
        return find === '' ? others : { ...others, find };
      }),
    ).pipe(
      debounceTime(200),
      distinctUntilChanged((a, b) => JSON.stringify(a) === JSON.stringify(b)),
      switchMap((params) =>
        params === null
          ? of(null)
          : this.api.personSurnames(params).pipe(
              map((result) => result.surnames.map((s) => ({ surname: s.untrusted.surname, count: s.count }))),
              catchError(() => of([])),
            ),
      ),
    ),
    { initialValue: null },
  );

  protected readonly availableColumns = computed(() => columns.filter((c) => !c.editorsOnly || this.session.canEdit()));
  private readonly shown = signal<ColumnKey[]>(loadColumns());
  protected readonly shownColumns = computed(() => this.availableColumns().filter((c) => this.shown().includes(c.key)));

  constructor() {
    // The box follows the address when it changes from outside, as on Back or Reset.
    effect(() => {
      const q = this.query().q;
      untracked(() => {
        if (this.searchText().trim() !== q) {
          this.searchText.set(q);
        }
      });
    });
  }

  protected typed(text: string): void {
    this.searchText.set(text);
    clearTimeout(this.searchTimer);
    this.searchTimer = setTimeout(() => this.applySearch(), 300);
  }

  protected applySearch(): void {
    clearTimeout(this.searchTimer);
    const q = this.searchText().trim();
    if (q !== this.query().q) {
      this.navigate({ ...this.query(), q, page: 1 });
    }
  }

  protected clearSearch(): void {
    this.searchText.set('');
    this.applySearch();
  }

  protected setFacet(facet: 'sex' | 'status', values: string[]): void {
    this.navigate({ ...this.query(), [facet]: values, page: 1 });
  }

  protected addFilter(kind: FilterKind): void {
    const taken = this.chips().find((c) => c.filter.kind === 'surname');
    let filter = newFilter(kind);
    if (filter.kind === 'surname' && taken?.filter.kind === 'surname') {
      // The second surname filter does the other thing the first does.
      filter = { ...filter, op: taken.filter.op === 'any' ? 'none' : 'any' };
    }
    if (isFilled(filter)) {
      this.navigate({ ...this.query(), filters: [...this.query().filters, filter], page: 1 });
    } else {
      this.pending.update((list) => [...list, filter]);
    }
    // Opened once the menu has closed and given back focus.
    setTimeout(() => this.openFilter.set(filterKey(filter)));
  }

  protected changeFilter(key: string, changed: PeopleFilter): void {
    const newKey = filterKey(changed);
    let next = changed;
    // Two surname filters that come to do the same thing become one.
    const clash = newKey !== key ? this.chips().find((c) => c.key === newKey) : undefined;
    if (clash?.filter.kind === 'surname' && next.kind === 'surname') {
      next = { ...next, values: [...new Set([...clash.filter.values, ...next.values])] };
    }
    const kept = this.query().filters.filter((f) => filterKey(f) !== newKey || newKey === key);
    const index = kept.findIndex((f) => filterKey(f) === key);
    const filters = isFilled(next)
      ? index >= 0
        ? kept.map((f, i) => (i === index ? next : f))
        : [...kept, next]
      : kept.filter((_, i) => i !== index);
    this.pending.update((list) => [
      ...list.filter((f) => filterKey(f) !== key && filterKey(f) !== newKey),
      ...(isFilled(next) ? [] : [next]),
    ]);
    if (this.openFilter() === key) {
      this.openFilter.set(newKey);
    }
    this.navigate({ ...this.query(), filters, page: 1 });
  }

  protected removeFilter(key: string): void {
    this.pending.update((list) => list.filter((f) => filterKey(f) !== key));
    if (this.openFilter() === key) {
      this.openFilter.set(null);
    }
    if (this.query().filters.some((f) => filterKey(f) === key)) {
      this.navigate({ ...this.query(), filters: this.query().filters.filter((f) => filterKey(f) !== key), page: 1 });
    }
  }

  /** Clears the search and every filter, and keeps the order. */
  protected reset(): void {
    clearTimeout(this.searchTimer);
    this.pending.set([]);
    this.openFilter.set(null);
    this.searchText.set('');
    this.navigate({ ...this.query(), q: '', sex: [], status: [], filters: [], page: 1 });
  }

  /** Sorts by a column ascending, or flips it when the list is already sorted by it. */
  protected sortBy(sort: SortKey): void {
    const q = this.query();
    const dir = q.sort === sort && q.dir === 'asc' ? 'desc' : 'asc';
    this.navigate({ ...q, sort, dir, page: 1 });
  }

  protected sortIcon(sort: SortKey): string {
    const q = this.query();
    return q.sort !== sort ? 'lucideChevronsUpDown' : q.dir === 'asc' ? 'lucideArrowUp' : 'lucideArrowDown';
  }

  protected ariaSort(sort: SortKey): string {
    const q = this.query();
    return q.sort !== sort ? 'none' : q.dir === 'asc' ? 'ascending' : 'descending';
  }

  protected goToPage(page: number): void {
    this.navigate({ ...this.query(), page });
  }

  protected isShown(key: ColumnKey): boolean {
    return this.shown().includes(key);
  }

  protected toggleColumn(key: ColumnKey): void {
    const hiding = this.isShown(key);
    this.saveColumns(hiding ? this.shown().filter((k) => k !== key) : columns.map((c) => c.key).filter((k) => k === key || this.shown().includes(k)));
    // Hiding the column the list is sorted by goes back to the default order.
    if (hiding && this.query().sort === columns.find((c) => c.key === key)?.sort) {
      this.navigate({ ...this.query(), sort: 'added', dir: 'desc', page: 1 });
    }
  }

  protected resetColumns(): void {
    const sortColumn = columns.find((c) => c.sort === this.query().sort);
    this.saveColumns(defaultColumns);
    if (sortColumn && !defaultColumns.includes(sortColumn.key)) {
      this.navigate({ ...this.query(), sort: 'added', dir: 'desc', page: 1 });
    }
  }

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

  protected rangeText(list: PersonListResult): string {
    const first = (list.page - 1) * list.pageSize + 1;
    const last = Math.min(list.page * list.pageSize, list.total);
    const people = list.total === 1 ? 'person' : 'people';
    return first > list.total ? `${list.total} ${people}` : `${first}–${last} of ${list.total} ${people}`;
  }

  private saveColumns(keys: ColumnKey[]): void {
    this.shown.set(keys);
    writePreference(peopleColumnsKey, JSON.stringify(keys));
  }

  private navigate(query: PeopleQuery): void {
    void this.router.navigate([], { relativeTo: this.route, queryParams: peopleQueryParams(query), replaceUrl: true });
  }
}

/** The columns this browser last chose, or the default. */
function loadColumns(): ColumnKey[] {
  try {
    const saved: unknown = JSON.parse(readPreference(peopleColumnsKey) ?? 'null');
    if (Array.isArray(saved)) {
      return columns.map((c) => c.key).filter((k) => saved.includes(k));
    }
  } catch {
    // A value this page did not write is ignored.
  }
  return defaultColumns;
}
