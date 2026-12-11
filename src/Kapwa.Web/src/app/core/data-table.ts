import { Component, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { HlmTableImports } from '@spartan-ng/helm/table';
import { ColumnDef, FlexRender, RowData, flexRenderComponent, injectTable, tableFeatures } from '@tanstack/angular-table';

/** The table features the lists use: none beyond the core rows and columns. */
const features = tableFeatures({});

/** One column of a list of `T`. */
export type ListColumn<T extends RowData> = ColumnDef<typeof features, T>;

/** A cell that links to a record's page. The text is record text, so it is only ever interpolated. */
@Component({
  selector: 'app-record-link',
  imports: [RouterLink],
  template: `<a class="font-medium no-underline hover:underline" [routerLink]="link()">{{ text() }}</a>
    @if (note()) {
      <span class="also-written text-muted-foreground ml-2 text-sm">{{ note() }}</span>
    }`,
})
export class RecordLink {
  readonly link = input.required<string[]>();
  readonly text = input.required<string>();
  /** A muted line of text after the link, such as the other name a record was found by. */
  readonly note = input<string | null>(null);
}

/** What a column's `cell` returns to show a link to a record's page. */
export function recordLink(link: string[], text: string, note: string | null = null) {
  return flexRenderComponent(RecordLink, { inputs: { link, text, note } });
}

/** A cell that downloads a file. The text and the file name are record text, so they are only ever interpolated. */
@Component({
  selector: 'app-download-link',
  template: `<a class="font-medium no-underline hover:underline" [href]="href()" [attr.download]="fileName()">{{ text() }}</a>`,
})
export class DownloadLink {
  readonly href = input.required<string>();
  readonly text = input.required<string>();
  /** The name the browser saves the file under; empty when the file has none. */
  readonly fileName = input.required<string>();
}

/** What a column's `cell` returns to show a link that downloads a file. */
export function downloadLink(href: string, text: string, fileName: string) {
  return flexRenderComponent(DownloadLink, { inputs: { href, text, fileName } });
}

/** A list of records as a table: one row per record, with the columns the page gives. */
@Component({
  selector: 'app-data-table',
  imports: [FlexRender, HlmTableImports],
  template: `
    <div hlmTableContainer class="rounded-md border">
      <table hlmTable>
        <thead hlmTHead>
          @for (group of table.getHeaderGroups(); track group.id) {
            <tr hlmTr>
              @for (header of group.headers; track header.id) {
                <th hlmTh scope="col">
                  <ng-container *flexRenderHeader="header; let value">{{ value }}</ng-container>
                </th>
              }
            </tr>
          }
        </thead>
        <tbody hlmTBody>
          @for (row of table.getRowModel().rows; track row.id) {
            <tr hlmTr>
              @for (cell of row.getAllCells(); track cell.id) {
                <td hlmTd class="whitespace-normal">
                  <ng-container *flexRenderCell="cell; let value">{{ value }}</ng-container>
                </td>
              }
            </tr>
          }
        </tbody>
      </table>
    </div>
  `,
})
export class DataTable<T extends RowData> {
  readonly columns = input.required<ListColumn<T>[]>();
  readonly rows = input.required<T[]>();
  /** What tells one row from another, so a row is kept when the list is loaded again. */
  readonly rowId = input.required<(row: T) => string>();

  protected readonly table = injectTable<typeof features, T>(() => ({
    features,
    columns: this.columns(),
    data: this.rows(),
    getRowId: this.rowId(),
  }));
}
