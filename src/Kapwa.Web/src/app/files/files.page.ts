import { Component, computed, effect, inject, signal, untracked, viewChild } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router } from '@angular/router';
import { map } from 'rxjs';
import { ApiService } from '../core/api.service';
import { ListColumn, recordLink } from '../core/data-table';
import { fileTypeLabel, formatBytes, shownFileName } from '../core/files';
import { SearchHit, SearchResult, SourcePageView } from '../core/models';
import { RecentOrSearch } from '../core/recent-or-search';
import { RecordList } from '../core/record-list';
import { FileSheet } from './file-sheet';

/** How many files the page lists before a search. */
export const filesListed = 50;

/**
 * Lists the source files uploaded last, and searches them by name. A file's name opens it in the file sheet, where it
 * is renamed, given notes, tagged with the holdings it came from, downloaded or removed; the open file is kept in the
 * page's URL as `?file=`, so a link opens it again.
 */
@Component({
  imports: [RecordList, FileSheet],
  template: `
    <header class="mb-4 flex items-center justify-between gap-2">
      <h1 class="text-2xl font-semibold">Files</h1>
    </header>
    <app-record-list noun="files" searchLabel="Search files by name" [list]="list" [columns]="columns" [rowId]="rowId" />
    @if (message(); as text) {
      <p class="text-destructive mt-2 text-sm" role="alert">{{ text }}</p>
    }
    <app-file-sheet
      [file]="shownFile()"
      [holdings]="shownSource()?.holdings ?? []"
      [sourceTitle]="shownHit()?.untrusted?.sourceTitle ?? null"
      [loading]="shownHit() !== null && shownFile() === null"
      (closed)="sheetClosed()"
      (changed)="changed()"
      (failed)="message.set($event)"
    />
  `,
})
export class FilesPage {
  private readonly api = inject(ApiService);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);

  protected readonly list = new RecentOrSearch<SearchResult>((q) => (q === null ? this.api.recentFiles(filesListed) : this.api.search(q, 'file')));
  protected readonly columns: ListColumn<SearchHit>[] = [
    {
      id: 'name',
      header: 'Name',
      cell: ({ row }) => recordLink(['/files'], shownFileName(row.original.untrusted.nameAsWritten), null, { file: row.original.id }),
    },
    { id: 'type', header: 'Type', cell: ({ row }) => fileTypeLabel(row.original.contentType ?? ''), meta: { cellClass: 'whitespace-nowrap' } },
    { id: 'size', header: 'Size', cell: ({ row }) => formatBytes(row.original.byteSize ?? 0), meta: { cellClass: 'whitespace-nowrap tabular-nums' } },
    {
      id: 'source',
      header: 'Source',
      cell: ({ row }) => recordLink(['/sources', row.original.sourceId ?? ''], row.original.untrusted.sourceTitle ?? ''),
    },
    { id: 'repository', header: 'Repository', cell: ({ row }) => (row.original.untrusted.repositoryNames ?? []).join(', ') },
  ];
  protected readonly rowId = (hit: SearchHit) => hit.id;
  protected readonly message = signal<string | null>(null);

  private readonly sheet = viewChild.required(FileSheet);
  protected readonly rows = computed(() => this.list.found()?.results ?? []);
  private readonly fileId = toSignal(this.route.queryParamMap.pipe(map((params) => params.get('file'))), { initialValue: null });
  /** The search the address names, read as the list reads it: trimmed, or null when it names none. */
  private readonly addressSearch = toSignal(this.route.queryParamMap.pipe(map((params) => params.get('q')?.trim() || null)), {
    initialValue: null,
  });
  /**
   * The file the sheet has open. A renamed file can drop out of a search's results while it is open, so the sheet keeps
   * it until it is closed or removed.
   */
  private readonly openHit = signal<SearchHit | null>(null);
  /** The file the URL opens: one among the files listed, or the one the sheet already has open. */
  protected readonly shownHit = computed(() => {
    const id = this.fileId();
    const open = this.openHit();
    return this.rows().find((hit) => hit.id === id) ?? (open?.id === id ? open : null);
  });
  /** The sources of the files opened, loaded for each file's notes and the holdings it can be tagged with. */
  private readonly sources = signal<ReadonlyMap<string, SourcePageView>>(new Map());
  protected readonly shownSource = computed(() => {
    const sourceId = this.shownHit()?.sourceId;
    return sourceId ? (this.sources().get(sourceId) ?? null) : null;
  });
  protected readonly shownFile = computed(() => this.shownSource()?.files.find((file) => file.mediaId === this.fileId()) ?? null);
  private sheetOpen = false;

  constructor() {
    // The sheet follows the URL: open on a listed file, loading its source the first time, and closed otherwise. A file
    // the list does not hold opens nothing, but only once the list answers the address's search: until then its rows
    // belong to the search before, and a file the new one finds is still to come.
    effect(() => {
      const hit = this.shownHit();
      const listed = this.list.found() !== null && this.list.query() === this.addressSearch();
      untracked(() => {
        if (hit) {
          this.openHit.set(hit);
          if (hit.sourceId && !this.sources().has(hit.sourceId)) {
            this.loadSource(hit.sourceId);
          }
          if (!this.sheetOpen) {
            this.sheetOpen = true;
            this.message.set(null);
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

  private loadSource(sourceId: string): void {
    this.api.source(sourceId).subscribe({
      next: (source) => {
        this.sources.update((sources) => new Map(sources).set(sourceId, source));
        // A file its source no longer holds was removed: the sheet closes.
        const open = this.openHit();
        if (open?.sourceId === sourceId && open.id === this.fileId() && !source.files.some((file) => file.mediaId === open.id)) {
          this.showFile(null);
        }
      },
      error: () => this.message.set('Could not load the file. Try again.'),
    });
  }

  private showFile(mediaId: string | null, replaceUrl = true): void {
    void this.router.navigate([], { relativeTo: this.route, queryParams: { file: mediaId }, queryParamsHandling: 'merge', replaceUrl });
  }

  /**
   * The sheet closed. When the user closed it, the URL lets go of its file; when the page closed it because the URL
   * names another file, the URL keeps that one.
   */
  protected sheetClosed(): void {
    const closed = this.openHit();
    this.sheetOpen = false;
    this.openHit.set(null);
    if (this.fileId() !== null && this.fileId() === closed?.id) {
      this.showFile(null);
    }
  }

  /**
   * A file was renamed, tagged or removed: the list and the shown file's source load again, and the other sources are
   * loaded afresh when next opened. A file gone from its source closes the sheet; one only gone from the list stays open.
   */
  protected changed(): void {
    const sourceId = this.shownHit()?.sourceId;
    this.sources.update((sources) => new Map([...sources].filter(([id]) => id === sourceId)));
    if (sourceId) {
      this.loadSource(sourceId);
    }
    this.list.reload();
  }
}
