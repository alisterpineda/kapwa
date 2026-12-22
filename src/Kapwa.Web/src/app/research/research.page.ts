import { DatePipe } from '@angular/common';
import { Component, inject } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucidePlus, lucideX } from '@ng-icons/lucide';
import { HlmAlert } from '@spartan-ng/helm/alert';
import { HlmBadge } from '@spartan-ng/helm/badge';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmTableImports } from '@spartan-ng/helm/table';
import { catchError, distinctUntilChanged, map, of, switchMap } from 'rxjs';
import { ApiService } from '../core/api.service';
import { formatDate } from '../core/dates';
import { FacetFilter, FacetOption } from '../core/facet-filter';
import { label } from '../core/labels';
import { ColumnsMenu, ListEmpty, ListPager, ListSearch, SortHeader } from '../core/list-chrome';
import { ListControllerColumn, createListController } from '../core/list-controller';
import { ListQuerySpec } from '../core/list-query';
import { ResearchNoteTableResult } from '../core/models';
import { SessionService } from '../core/session.service';
import { researchNoteStates } from '../core/vocabulary';
import { NewRecords } from '../edit/new-records';

export const researchPageSize = 50;
export const researchColumnsKey = 'kapwa.research.columns';

type SortKey = 'title' | 'date' | 'added';
type ColumnKey = 'state' | 'date' | 'added';

// "none" picks the notes that have no state.
const stateValues: readonly string[] = [...researchNoteStates, 'none'];
// The list sends no counts, so the options show none.
const stateOptions: FacetOption[] = stateValues.map((value) => ({ value, label: value === 'none' ? 'No state' : label(value), count: null }));

const querySpec: ListQuerySpec<SortKey, never> = {
  sorts: ['title', 'date', 'added'],
  defaultSort: 'added',
  defaultDir: 'desc',
  facets: { state: stateValues },
  filters: {},
};

const columns: ListControllerColumn<ColumnKey, SortKey>[] = [
  { key: 'state', label: 'State', sort: null },
  { key: 'date', label: 'Date', sort: 'date' },
  { key: 'added', label: 'Added', sort: 'added' },
];

const defaultColumns: readonly ColumnKey[] = ['state', 'date'];

type Loaded = { result: ResearchNoteTableResult; failed: false } | { result: null; failed: true };

/** Lists the research notes in the tree as a filterable, sortable, paged table. */
@Component({
  imports: [ColumnsMenu, DatePipe, FacetFilter, HlmAlert, HlmBadge, HlmButton, HlmTableImports, ListEmpty, ListPager, ListSearch, NgIcon, RouterLink, SortHeader],
  providers: [provideIcons({ lucidePlus, lucideX })],
  template: `
    @let q = ctrl.query();
    <header class="mb-4 flex items-center justify-between gap-2">
      <h1 class="text-2xl font-semibold">Research</h1>
      @if (session.canEdit()) {
        <button hlmBtn type="button" (click)="newRecords.create('researchNotes')"><ng-icon name="lucidePlus" />New research note</button>
      }
    </header>

    <div role="toolbar" aria-label="Search and filter research notes" class="flex flex-wrap items-center gap-2">
      <app-list-search
        inputId="research-search"
        placeholder="Search research notes…"
        ariaLabel="Search research notes by title and text"
        [value]="ctrl.searchText()"
        (valueChange)="ctrl.typed($event)"
        (apply)="ctrl.applySearch()"
        (clear)="ctrl.clearSearch()"
      />
      <app-facet-filter label="State" [options]="stateOptions" [picked]="q.facets['state'] ?? []" (pickedChange)="ctrl.setFacet('state', $event)" />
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

    @let state = loaded();
    @if (state?.failed) {
      <div hlmAlert variant="destructive" class="mt-4">Could not load the research notes. Try again.</div>
    } @else if (state?.result; as list) {
      @if (list.total === 0) {
        <app-list-empty [narrowed]="ctrl.narrowed()" plural="research notes" (reset)="ctrl.reset()" />
      } @else {
        <div hlmTableContainer class="research-notes mt-4 rounded-md border">
          <table hlmTable>
            <thead hlmTHead>
              <tr hlmTr>
                <th hlmTh scope="col" [attr.aria-sort]="ctrl.ariaSort('title')">
                  <app-sort-header label="Title" [active]="q.sort === 'title'" [dir]="q.dir" (sorted)="ctrl.sortBy('title')" />
                </th>
                @for (column of ctrl.shownColumns(); track column.key) {
                  <th hlmTh scope="col" [attr.aria-sort]="column.sort ? ctrl.ariaSort(column.sort) : null">
                    @if (column.sort; as sort) {
                      <app-sort-header [label]="column.label" [active]="q.sort === sort" [dir]="q.dir" (sorted)="ctrl.sortBy(sort)" />
                    } @else {
                      {{ column.label }}
                    }
                  </th>
                }
              </tr>
            </thead>
            <tbody hlmTBody>
              @for (note of list.results; track note.id) {
                <tr hlmTr>
                  <td hlmTd class="whitespace-normal">
                    <a class="font-medium no-underline hover:underline" [routerLink]="['/research', note.id]">{{ note.untrusted.title }}</a>
                    @if (note.isPrivate) {
                      <span hlmBadge variant="secondary" class="ms-2">Private</span>
                    }
                  </td>
                  @for (column of ctrl.shownColumns(); track column.key) {
                    <td hlmTd>
                      @switch (column.key) {
                        @case ('state') {
                          @if (note.state) {
                            <span hlmBadge variant="outline">{{ label(note.state) }}</span>
                          } @else {
                            <span class="text-muted-foreground">—</span>
                          }
                        }
                        @case ('date') {
                          @if (note.date) {
                            <span class="whitespace-nowrap tabular-nums">{{ formatDate(note.date) }}</span>
                          } @else {
                            <span class="text-muted-foreground">—</span>
                          }
                        }
                        @case ('added') {
                          <span class="text-muted-foreground whitespace-nowrap">{{ note.addedAt | date: 'mediumDate' }}</span>
                        }
                      }
                    </td>
                  }
                </tr>
              }
            </tbody>
          </table>
        </div>
        <app-list-pager [page]="list.page" [pageSize]="list.pageSize" [total]="list.total" singular="research note" plural="research notes" (pageChange)="ctrl.goToPage($event)" />
      }
    }
  `,
})
export class ResearchPage {
  protected readonly session = inject(SessionService);
  private readonly api = inject(ApiService);
  protected readonly newRecords = inject(NewRecords);

  protected readonly stateOptions = stateOptions;
  protected readonly label = label;
  protected readonly formatDate = formatDate;

  protected readonly ctrl = createListController<SortKey, never, ColumnKey>({
    spec: querySpec,
    filterKinds: [],
    columns,
    defaultColumns,
    columnsStorageKey: researchColumnsKey,
    pageSize: researchPageSize,
  });

  protected readonly loaded = toSignal(
    toObservable(this.ctrl.requestParams).pipe(
      distinctUntilChanged((a, b) => JSON.stringify(a) === JSON.stringify(b)),
      switchMap((params) =>
        this.api.listResearchNotes(params).pipe(
          map((result): Loaded => ({ result, failed: false })),
          catchError(() => of<Loaded>({ result: null, failed: true })),
        ),
      ),
    ),
  );
}
