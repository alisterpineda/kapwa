import { Injectable, signal } from '@angular/core';

/** What a page calls its record: `name` in the header's trail and `tab` in the browser tab's title. */
interface PageName {
  name: string;
  tab: string;
}

/** What the records that pages have opened are called, by ID, so the header's trail and the tab can name the page that is open. */
@Injectable({ providedIn: 'root' })
export class PageNames {
  private readonly names = signal<ReadonlyMap<string, PageName>>(new Map());

  /** The name a page gave the record `id`, or null while no page has. */
  of(id: string): string | null {
    return this.names().get(id)?.name ?? null;
  }

  /** What the browser tab calls the record `id`, or null while no page has named it. */
  tabOf(id: string): string | null {
    return this.names().get(id)?.tab ?? null;
  }

  /** Names the record `id`. `tab` is for a record whose name alone would not tell its tab from another's. */
  set(id: string, name: string, tab = name): void {
    const known = this.names().get(id);
    if (known?.name !== name || known.tab !== tab) {
      this.names.update((names) => new Map(names).set(id, { name, tab }));
    }
  }
}
