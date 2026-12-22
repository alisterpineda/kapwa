import { Component, inject, input, output } from '@angular/core';
import { map } from 'rxjs';
import { ApiService } from '../core/api.service';
import { ResearchNoteTableItem } from '../core/models';
import { TypedSearch } from '../edit/picker-search';
import { SearchBox } from '../edit/search-box';
import { noteMeta } from './research-lines';

/** How many research notes the list offers. */
const noteCount = 8;

/** A search box that looks for research notes by title and text while the user types, as `Typeahead` does for records. */
@Component({
  selector: 'app-research-note-picker',
  imports: [SearchBox],
  host: { class: 'block' },
  template: `
    <app-search-box
      label="Research note"
      placeholder="Search research notes by title or text"
      [search]="search"
      [titleOf]="titleOf"
      [metaOf]="noteMeta"
      (picked)="picked.emit($event)"
      (typed)="typed.emit($event)"
    />
  `,
})
export class ResearchNotePicker {
  /** The ID of a note never offered: the one being linked. */
  readonly exclude = input.required<string>();

  readonly picked = output<ResearchNoteTableItem>();
  /** Fires when the user types, so what was picked no longer shows. */
  readonly typed = output<string>();

  private readonly api = inject(ApiService);
  protected readonly search = new TypedSearch<ResearchNoteTableItem>((q) =>
    this.api.listResearchNotes({ q, pageSize: String(noteCount) }).pipe(
      map(({ results, total }) => ({ results: results.filter((note) => note.id !== this.exclude()), truncated: total > results.length })),
    ),
  );

  protected readonly titleOf = (note: ResearchNoteTableItem) => note.untrusted.title;
  protected readonly noteMeta = noteMeta;
}
