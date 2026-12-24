import { Component, inject, input, output } from '@angular/core';
import { map } from 'rxjs';
import { ApiService } from '../core/api.service';
import { MemoTableItem } from '../core/models';
import { TypedSearch } from '../edit/picker-search';
import { SearchBox } from '../edit/search-box';
import { memoMeta } from './memo-lines';

/** How many memos the list offers. */
const memoCount = 8;

/** A search box that looks for memos by title and text while the user types, as `Typeahead` does for records. */
@Component({
  selector: 'app-memo-picker',
  imports: [SearchBox],
  host: { class: 'block' },
  template: `
    <app-search-box
      label="Memo"
      placeholder="Search memos by title or text"
      [search]="search"
      [titleOf]="titleOf"
      [metaOf]="memoMeta"
      (picked)="picked.emit($event)"
      (typed)="typed.emit($event)"
    />
  `,
})
export class MemoPicker {
  /** The ID of a memo never offered: the one being linked. */
  readonly exclude = input.required<string>();

  readonly picked = output<MemoTableItem>();
  /** Fires when the user types, so what was picked no longer shows. */
  readonly typed = output<string>();

  private readonly api = inject(ApiService);
  protected readonly search = new TypedSearch<MemoTableItem>((q) =>
    this.api.listMemos({ q, pageSize: String(memoCount) }).pipe(
      map(({ results, total }) => ({ results: results.filter((memo) => memo.id !== this.exclude()), truncated: total > results.length })),
    ),
  );

  protected readonly titleOf = (memo: MemoTableItem) => memo.untrusted.title;
  protected readonly memoMeta = memoMeta;
}
