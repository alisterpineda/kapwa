import { Component, inject } from '@angular/core';
import { ApiService, mediaUrl } from '../core/api.service';
import { ListColumn, downloadLink, recordLink } from '../core/data-table';
import { fileTypeLabel, formatBytes, shownFileName } from '../core/files';
import { SearchHit, SearchResult } from '../core/models';
import { RecentOrSearch } from '../core/recent-or-search';
import { RecordList } from '../core/record-list';

/** How many files the page lists before a search. */
export const filesListed = 50;

/** Lists the source files uploaded last, and searches them by file name or caption. A file is changed on its source's page. */
@Component({
  imports: [RecordList],
  template: `
    <header class="mb-4 flex items-center justify-between gap-2">
      <h1 class="text-2xl font-semibold">Files</h1>
    </header>
    <app-record-list noun="files" searchLabel="Search files by name or caption" [list]="list" [columns]="columns" [rowId]="rowId" />
  `,
})
export class FilesPage {
  private readonly api = inject(ApiService);

  protected readonly list = new RecentOrSearch<SearchResult>((q) => (q === null ? this.api.recentFiles(filesListed) : this.api.search(q, 'file')));
  protected readonly columns: ListColumn<SearchHit>[] = [
    {
      id: 'name',
      header: 'Name',
      cell: ({ row }) => {
        const name = row.original.untrusted.nameAsWritten;
        return downloadLink(mediaUrl(row.original.id), shownFileName(name), name ?? '');
      },
    },
    { id: 'caption', header: 'Caption', cell: ({ row }) => row.original.untrusted.caption ?? '' },
    { id: 'type', header: 'Type', cell: ({ row }) => fileTypeLabel(row.original.contentType ?? '') },
    { id: 'size', header: 'Size', cell: ({ row }) => formatBytes(row.original.byteSize ?? 0) },
    {
      id: 'source',
      header: 'Source',
      cell: ({ row }) => recordLink(['/sources', row.original.sourceId ?? ''], row.original.untrusted.sourceTitle ?? ''),
    },
    { id: 'repository', header: 'Repository', cell: ({ row }) => (row.original.untrusted.repositoryNames ?? []).join(', ') },
  ];
  protected readonly rowId = (hit: SearchHit) => hit.id;
}
