import { Component, Signal, WritableSignal, computed, effect, input, output, untracked } from '@angular/core';
import { NgIcon, provideIcons } from '@ng-icons/core';
import {
  lucideArrowDown,
  lucideArrowUp,
  lucideChevronLeft,
  lucideChevronRight,
  lucideChevronsUpDown,
  lucideListFilter,
  lucideSearch,
  lucideSearchX,
  lucideSettings2,
  lucideX,
} from '@ng-icons/lucide';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmDropdownMenuImports } from '@spartan-ng/helm/dropdown-menu';
import { HlmInputGroupImports } from '@spartan-ng/helm/input-group';
import { FilterChip, FilterChipConfig, FilterPickOption } from './filter-chip';
import { ListColumnDef, ListFilter, SortDir } from './list-query';
import { PageNotice } from './page-notice';

/** The toolbar search box shared by every list page. */
@Component({
  selector: 'app-list-search',
  imports: [HlmInputGroupImports, NgIcon],
  providers: [provideIcons({ lucideSearch, lucideX })],
  template: `
    <hlm-input-group class="w-full sm:w-64">
      <input
        hlmInputGroupInput
        [id]="inputId()"
        type="search"
        [placeholder]="placeholder()"
        [attr.aria-label]="ariaLabel()"
        [value]="value()"
        (input)="valueChange.emit($any($event.target).value)"
        (keydown.enter)="apply.emit()"
      />
      <hlm-input-group-addon>
        <ng-icon name="lucideSearch" />
      </hlm-input-group-addon>
      @if (value() !== '') {
        <hlm-input-group-addon align="inline-end">
          <button hlmInputGroupButton size="icon-xs" aria-label="Clear search" (click)="clear.emit()">
            <ng-icon name="lucideX" />
          </button>
        </hlm-input-group-addon>
      }
    </hlm-input-group>
  `,
})
export class ListSearch {
  readonly inputId = input.required<string>();
  readonly placeholder = input.required<string>();
  readonly ariaLabel = input.required<string>();
  readonly value = input.required<string>();
  readonly valueChange = output<string>();
  readonly apply = output<void>();
  readonly clear = output<void>();
}

/** A sortable column header button that shows the current sort direction and toggles it on click. */
@Component({
  selector: 'app-sort-header',
  imports: [HlmButton, NgIcon],
  providers: [provideIcons({ lucideArrowDown, lucideArrowUp, lucideChevronsUpDown })],
  template: `
    <button
      hlmBtn
      variant="ghost"
      type="button"
      [class]="numeric() ? '-me-2 px-2' : '-ms-2.5'"
      (click)="sorted.emit()"
    >
      {{ label() }}<ng-icon [name]="icon()" [class.text-muted-foreground]="!active()" />
    </button>
  `,
})
export class SortHeader {
  readonly label = input.required<string>();
  readonly active = input.required<boolean>();
  readonly dir = input.required<SortDir>();
  readonly numeric = input(false);
  readonly sorted = output<void>();

  protected readonly icon = computed(() => (!this.active() ? 'lucideChevronsUpDown' : this.dir() === 'asc' ? 'lucideArrowUp' : 'lucideArrowDown'));
}

/** The Columns dropdown menu that toggles optional columns and resets them to default. */
@Component({
  selector: 'app-columns-menu',
  imports: [HlmButton, HlmDropdownMenuImports, NgIcon],
  providers: [provideIcons({ lucideSettings2 })],
  template: `
    <button hlmBtn variant="outline" size="sm" type="button" [hlmDropdownMenuTrigger]="menu" align="end">
      <ng-icon name="lucideSettings2" />Columns
    </button>
    <ng-template #menu>
      <hlm-dropdown-menu class="min-w-52">
        <div hlmDropdownMenuLabel>Shown columns</div>
        @for (column of columns(); track column.key) {
          <button hlmDropdownMenuCheckbox type="button" keepOpen [checked]="shown().includes(column.key)" (triggered)="toggle.emit(column.key)">
            <hlm-dropdown-menu-checkbox-indicator />
            {{ column.label }}
          </button>
        }
        <div hlmDropdownMenuSeparator></div>
        <button hlmDropdownMenuItem type="button" (triggered)="resetToDefault.emit()">Reset to default</button>
      </hlm-dropdown-menu>
    </ng-template>
  `,
})
export class ColumnsMenu {
  readonly columns = input.required<readonly ListColumnDef[]>();
  readonly shown = input.required<readonly string[]>();
  readonly toggle = output<string>();
  readonly resetToDefault = output<void>();
}

/** The range count and previous/next page buttons below a list table. */
@Component({
  selector: 'app-list-pager',
  imports: [HlmButton, NgIcon],
  providers: [provideIcons({ lucideChevronLeft, lucideChevronRight })],
  template: `
    <div class="text-muted-foreground mt-2 flex items-center justify-between gap-2 text-sm">
      <p class="range">{{ rangeText() }}</p>
      @if (total() > pageSize()) {
        <div class="flex items-center gap-2">
          <button hlmBtn variant="outline" size="icon-sm" type="button" aria-label="Previous page" [disabled]="page() <= 1" (click)="pageChange.emit(page() - 1)">
            <ng-icon name="lucideChevronLeft" />
          </button>
          <button
            hlmBtn
            variant="outline"
            size="icon-sm"
            type="button"
            aria-label="Next page"
            [disabled]="page() * pageSize() >= total()"
            (click)="pageChange.emit(page() + 1)"
          >
            <ng-icon name="lucideChevronRight" />
          </button>
        </div>
      }
    </div>
  `,
})
export class ListPager {
  readonly page = input.required<number>();
  readonly pageSize = input.required<number>();
  readonly total = input.required<number>();
  readonly singular = input.required<string>();
  readonly plural = input.required<string>();
  readonly pageChange = output<number>();

  constructor() {
    // A page past the last, from an old address or after a row left the list, moves to the last page that has rows:
    // there the buttons to page back would be missing whenever the rows left fit on one page.
    effect(() => {
      const last = Math.ceil(this.total() / this.pageSize());
      if (last >= 1 && this.page() > last) {
        untracked(() => this.pageChange.emit(last));
      }
    });
  }

  protected readonly rangeText = computed(() => {
    const total = this.total();
    const first = (this.page() - 1) * this.pageSize() + 1;
    const last = Math.min(this.page() * this.pageSize(), total);
    const noun = total === 1 ? this.singular() : this.plural();
    return first > total ? `${total} ${noun}` : `${first}–${last} of ${total} ${noun}`;
  });
}

/** The empty state for a list: no matches (with Clear button) or no records yet. */
@Component({
  selector: 'app-list-empty',
  imports: [HlmButton, PageNotice],
  providers: [provideIcons({ lucideSearchX })],
  template: `
    @if (narrowed()) {
      <app-page-notice
        class="mt-4"
        icon="lucideSearchX"
        [heading]="'No ' + plural() + ' match'"
        text="Try a shorter search or fewer filters."
        [inPage]="true"
      >
        <button hlmBtn variant="outline" size="sm" type="button" (click)="reset.emit()">Clear search and filters</button>
      </app-page-notice>
    } @else {
      <p class="text-muted-foreground mt-4">{{ none() ?? 'No ' + plural() + ' yet.' }}</p>
    }
  `,
})
export class ListEmpty {
  readonly narrowed = input.required<boolean>();
  readonly plural = input.required<string>();
  /** What to say when the list holds nothing, where "No … yet." does not fit. */
  readonly none = input<string>();
  readonly reset = output<void>();
}

/** The "Filter" dropdown button shared by list pages with addable filter chips. */
@Component({
  selector: 'app-add-filter-menu',
  imports: [HlmButton, HlmDropdownMenuImports, NgIcon],
  providers: [provideIcons({ lucideListFilter })],
  host: { class: 'contents' },
  template: `
    @if (addable().length > 0) {
      <button hlmBtn variant="outline" size="sm" type="button" [hlmDropdownMenuTrigger]="menu" align="start">
        <ng-icon name="lucideListFilter" data-icon="inline-start" aria-hidden="true" />Filter
      </button>
      <ng-template #menu>
        <hlm-dropdown-menu class="min-w-48">
          <div hlmDropdownMenuLabel>Filter by</div>
          @for (kind of addable(); track kind) {
            <button hlmDropdownMenuItem type="button" (triggered)="added.emit(kind)">{{ configs()[kind].title }}</button>
          }
        </hlm-dropdown-menu>
      </ng-template>
    }
  `,
})
export class AddFilterMenu {
  readonly addable = input.required<readonly string[]>();
  readonly configs = input.required<Record<string, FilterChipConfig>>();
  readonly added = output<string>();
}

/** The toolbar "Reset" button shown while any search or filter narrows a list. */
@Component({
  selector: 'app-reset-filters',
  imports: [HlmButton, NgIcon],
  providers: [provideIcons({ lucideX })],
  host: { class: 'contents' },
  template: `
    @if (shown()) {
      <button hlmBtn variant="ghost" size="sm" type="button" (click)="reset.emit()">
        Reset<ng-icon name="lucideX" data-icon="inline-end" aria-hidden="true" />
      </button>
    }
  `,
})
export class ResetFilters {
  readonly shown = input.required<boolean>();
  readonly reset = output<void>();
}

/** Controller shape required by `FilterChipList` (fulfilled by `createListController`). */
export interface FilterChipController<K extends string = string> {
  readonly chips: Signal<readonly { key: string; filter: ListFilter<K> }[]>;
  readonly openFilter: WritableSignal<string | null>;
  readonly pickFind: WritableSignal<string>;
  readonly knownLabels: Signal<ReadonlyMap<string, string>>;
  optionsFor(key: string, kind: K): FilterPickOption[] | null;
  changeFilter(key: string, next: ListFilter<K>): void;
  removeFilter(key: string): void;
}

/** The row of active filter chips below a list page's toolbar. */
@Component({
  selector: 'app-filter-chip-list',
  imports: [FilterChip],
  host: { class: 'contents' },
  template: `
    @let c = ctrl();
    @if (c.chips().length > 0) {
      <ul class="flex flex-wrap gap-2" aria-label="Filters">
        @for (chip of c.chips(); track chip.key) {
          <li
            appFilterChip
            [filter]="chip.filter"
            [config]="configs()[chip.filter.kind]"
            [options]="c.optionsFor(chip.key, chip.filter.kind)"
            [labels]="c.knownLabels()"
            [open]="c.openFilter() === chip.key"
            [find]="c.openFilter() === chip.key ? c.pickFind() : ''"
            (openChange)="c.openFilter.set($event ? chip.key : null); c.pickFind.set('')"
            (findChange)="c.pickFind.set($event)"
            (changed)="c.changeFilter(chip.key, $any($event))"
            (removed)="c.removeFilter(chip.key)"
          ></li>
        }
      </ul>
    }
  `,
})
export class FilterChipList {
  // eslint-disable-next-line @typescript-eslint/no-explicit-any
  readonly ctrl = input.required<FilterChipController<any>>();
  readonly configs = input.required<Record<string, FilterChipConfig>>();
}
