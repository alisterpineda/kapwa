import { DatePipe } from '@angular/common';
import { Component, computed, effect, inject, signal, untracked, viewChild } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideListFilter, lucideX } from '@ng-icons/lucide';
import { HlmAlert } from '@spartan-ng/helm/alert';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmDropdownMenuImports } from '@spartan-ng/helm/dropdown-menu';
import { HlmTableImports } from '@spartan-ng/helm/table';
import { catchError, distinctUntilChanged, map, of, switchMap } from 'rxjs';
import { ApiService } from '../core/api.service';
import { FacetFilter, FacetOption } from '../core/facet-filter';
import { fileTypeLabel, formatBytes, shownFileName } from '../core/files';
import { FilterChip, FilterChipConfig } from '../core/filter-chip';
import { ColumnsMenu, ListEmpty, ListPager, ListSearch, SortHeader } from '../core/list-chrome';
import { ListControllerColumn, createListController } from '../core/list-controller';
import { ListQuerySpec } from '../core/list-query';
import { FileTableItem, FileTableResult, SourcePageView } from '../core/models';
import { Toasts } from '../core/toasts';
import { FileSheet } from './file-sheet';

export const filesPageSize = 50;
export const filesColumnsKey = 'kapwa.files.columns';

type SortKey = 'name' | 'type' | 'size' | 'source' | 'uploaded';
type FilterKind = 'repository' | 'source';
type ColumnKey = 'type' | 'size' | 'source' | 'repository' | 'uploaded';

const typeValues = ['jpeg', 'png', 'webp', 'tiff', 'pdf', 'zip', 'other'] as const;
const typeOptionLabels: Record<string, string> = {
  jpeg: 'JPEG',
  png: 'PNG',
  webp: 'WebP',
  tiff: 'TIFF',
  pdf: 'PDF',
  zip: 'ZIP',
  other: 'Other',
};

const querySpec: ListQuerySpec<SortKey, FilterKind> = {
  sorts: ['name', 'type', 'size', 'source', 'uploaded'],
  defaultSort: 'uploaded',
  defaultDir: 'desc',
  facets: { type: typeValues },
  filters: {
    repository: 'pick',
    source: 'pick',
  },
};

const columns: ListControllerColumn<ColumnKey, SortKey>[] = [
  { key: 'type', label: 'Type', sort: 'type' },
  { key: 'size', label: 'Size', sort: 'size', numeric: true },
  { key: 'source', label: 'Source', sort: 'source' },
  { key: 'repository', label: 'Repository', sort: null },
  { key: 'uploaded', label: 'Uploaded', sort: 'uploaded' },
];

const defaultColumns: readonly ColumnKey[] = ['type', 'size', 'source', 'repository', 'uploaded'];
const filterKinds: FilterKind[] = ['repository', 'source'];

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
};

type Loaded = { result: FileTableResult; failed: false; queryKey: string } | { result: null; failed: true; queryKey: string };

/**
 * Lists the source files as a filterable, sortable, paged table. A file's name opens it in the file sheet, keeping
 * `?file=` alongside `?q=` and any active filters in the address.
 */
@Component({
  imports: [
    ColumnsMenu,
    DatePipe,
    FacetFilter,
    FileSheet,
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
  providers: [provideIcons({ lucideListFilter, lucideX })],
  template: `
    @let q = ctrl.query();
    <header class="mb-4 flex items-center justify-between gap-2">
      <h1 class="text-2xl font-semibold">Files</h1>
    </header>

    <div class="flex flex-col gap-2.5">
      <div role="toolbar" aria-label="Search and filter files" class="flex flex-wrap items-center gap-2">
        <app-list-search
          inputId="files-search"
          placeholder="Search files…"
          ariaLabel="Search files by name"
          [value]="ctrl.searchText()"
          (valueChange)="ctrl.typed($event)"
          (apply)="ctrl.applySearch()"
          (clear)="ctrl.clearSearch()"
        />
        <app-facet-filter label="Type" [options]="typeOptions()" [picked]="q.facets['type'] ?? []" (pickedChange)="ctrl.setFacet('type', $event)" />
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
      <div hlmAlert variant="destructive" class="mt-4">Could not load the files. Try again.</div>
    } @else if (state?.result; as list) {
      @if (list.total === 0) {
        <app-list-empty [narrowed]="ctrl.narrowed()" plural="files" (reset)="ctrl.reset()" />
      } @else {
        <div hlmTableContainer class="files mt-4 rounded-md border">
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
              @for (file of list.results; track file.id) {
                <tr hlmTr>
                  <td hlmTd class="whitespace-normal">
                    <a
                      class="font-medium no-underline hover:underline"
                      [routerLink]="['/files']"
                      [queryParams]="{ file: file.id }"
                      queryParamsHandling="merge"
                      >{{ shownFileName(file.untrusted.name) }}</a
                    >
                  </td>
                  @for (column of ctrl.shownColumns(); track column.key) {
                    <td hlmTd [class.text-end]="column.numeric" [class.tabular-nums]="column.numeric" [class.whitespace-normal]="column.key === 'source' || column.key === 'repository'">
                      @switch (column.key) {
                        @case ('type') {
                          <span class="whitespace-nowrap">{{ fileTypeLabel(file.contentType) }}</span>
                        }
                        @case ('size') {
                          <span class="whitespace-nowrap">{{ formatBytes(file.byteSize) }}</span>
                        }
                        @case ('source') {
                          <a class="font-medium no-underline hover:underline" [routerLink]="['/sources', file.sourceId]">{{ file.untrusted.sourceTitle }}</a>
                        }
                        @case ('repository') {
                          <span [class.text-muted-foreground]="file.untrusted.repositoryNames.length === 0">{{ file.untrusted.repositoryNames.join(', ') || '—' }}</span>
                        }
                        @case ('uploaded') {
                          <span class="text-muted-foreground whitespace-nowrap">{{ file.uploadedAt | date: 'mediumDate' }}</span>
                        }
                      }
                    </td>
                  }
                </tr>
              }
            </tbody>
          </table>
        </div>
        <app-list-pager [page]="list.page" [pageSize]="list.pageSize" [total]="list.total" singular="file" plural="files" (pageChange)="ctrl.goToPage($event)" />
      }
    }

    <app-file-sheet
      [file]="shownFile()"
      [holdings]="shownSource()?.holdings ?? []"
      [sourceTitle]="shownHit()?.untrusted?.sourceTitle ?? null"
      [loading]="shownHit() !== null && shownFile() === null"
      (closed)="sheetClosed()"
      (changed)="changed()"
      (failed)="toasts.error($event.title, $event.description)"
    />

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
export class FilesPage {
  private readonly api = inject(ApiService);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  protected readonly toasts = inject(Toasts);

  protected readonly filterConfigs = filterConfigs;
  protected readonly shownFileName = shownFileName;
  protected readonly fileTypeLabel = fileTypeLabel;
  protected readonly formatBytes = formatBytes;

  private readonly fileId = toSignal(this.route.queryParamMap.pipe(map((params) => params.get('file'))), {
    initialValue: this.route.snapshot.queryParamMap.get('file'),
  });
  private readonly reloadTick = signal(0);

  protected readonly ctrl = createListController<SortKey, FilterKind, ColumnKey>({
    spec: querySpec,
    filterKinds,
    columns,
    defaultColumns,
    columnsStorageKey: filesColumnsKey,
    pageSize: filesPageSize,
    extraParams: () => {
      const file = this.fileId();
      return file ? { file } : {};
    },
    loadPickOptions: (kind, params) => {
      const call = kind === 'repository' ? this.api.fileRepositories(params) : this.api.fileSources(params);
      return call.pipe(map((r) => r.options.map((o) => ({ value: o.id, label: o.untrusted.label, count: o.count }))));
    },
  });

  private readonly requestKey = computed(() => JSON.stringify(this.ctrl.requestParams()));
  private readonly request = computed(() => ({
    params: this.ctrl.requestParams(),
    key: this.requestKey(),
    tick: this.reloadTick(),
  }));

  protected readonly loaded = toSignal(
    toObservable(this.request).pipe(
      distinctUntilChanged((a, b) => a.key === b.key && a.tick === b.tick),
      switchMap(({ params, key }) =>
        this.api.listFiles(params).pipe(
          map((result): Loaded => ({ result, failed: false, queryKey: key })),
          catchError(() => of<Loaded>({ result: null, failed: true, queryKey: key })),
        ),
      ),
    ),
  );

  private readonly facets = computed(() => this.loaded()?.result?.facets ?? null);
  protected readonly typeOptions = computed<FacetOption[]>(() =>
    typeValues.map((value) => ({ value, label: typeOptionLabels[value], count: this.facets()?.type[value] ?? null })),
  );

  // File sheet state (keeps ?file= beside ?q= and filters).
  private readonly sheet = viewChild.required(FileSheet);
  protected readonly rows = computed(() => this.loaded()?.result?.results ?? []);
  private readonly openHit = signal<FileTableItem | null>(null);
  protected readonly shownHit = computed(() => {
    const id = this.fileId();
    const open = this.openHit();
    return this.rows().find((hit) => hit.id === id) ?? (open?.id === id ? open : null);
  });
  private readonly sources = signal<ReadonlyMap<string, SourcePageView>>(new Map());
  protected readonly shownSource = computed(() => {
    const sourceId = this.shownHit()?.sourceId;
    return sourceId ? (this.sources().get(sourceId) ?? null) : null;
  });
  protected readonly shownFile = computed(() => this.shownSource()?.files.find((file) => file.mediaId === this.fileId()) ?? null);
  private sheetOpen = false;

  constructor() {
    effect(() => {
      const rows = this.rows();
      if (rows.length > 0) {
        const entries: [string, string][] = [];
        for (const row of rows) {
          entries.push([row.sourceId, row.untrusted.sourceTitle]);
          row.repositoryIds.forEach((id, i) => {
            const name = row.untrusted.repositoryNames[i];
            if (name) {
              entries.push([id, name]);
            }
          });
        }
        untracked(() => this.ctrl.rememberLabels(entries));
      }
    });

    // The sheet follows ?file= once the list for the current address has arrived.
    effect(() => {
      const hit = this.shownHit();
      const state = this.loaded();
      const listed = state !== undefined && !state.failed && state.queryKey === this.requestKey();
      untracked(() => {
        if (hit) {
          this.openHit.set(hit);
          if (!this.sources().has(hit.sourceId)) {
            this.loadSource(hit.sourceId);
          }
          if (!this.sheetOpen) {
            this.sheetOpen = true;
            this.sheet().open();
          }
        } else if (this.sheetOpen) {
          this.sheetOpen = false;
          this.sheet().close();
        } else if (listed && this.fileId() !== null) {
          this.showFile(null);
        }
      });
    });
  }

  protected sheetClosed(): void {
    const closed = this.openHit();
    this.sheetOpen = false;
    this.openHit.set(null);
    if (this.fileId() !== null && this.fileId() === closed?.id) {
      this.showFile(null);
    }
  }

  protected changed(): void {
    const sourceId = this.shownHit()?.sourceId;
    this.sources.update((sources) => new Map([...sources].filter(([id]) => id === sourceId)));
    if (sourceId) {
      this.loadSource(sourceId);
    }
    this.reloadTick.update((n) => n + 1);
  }

  private loadSource(sourceId: string): void {
    this.api.source(sourceId).subscribe({
      next: (source) => {
        this.sources.update((sources) => new Map(sources).set(sourceId, source));
        const open = this.openHit();
        if (open?.sourceId === sourceId && open.id === this.fileId() && !source.files.some((file) => file.mediaId === open.id)) {
          this.showFile(null);
        }
      },
      error: () => this.toasts.error('Could not load the file. Try again.'),
    });
  }

  private showFile(mediaId: string | null, replaceUrl = true): void {
    void this.router.navigate([], { relativeTo: this.route, queryParams: { file: mediaId }, queryParamsHandling: 'merge', replaceUrl });
  }
}
