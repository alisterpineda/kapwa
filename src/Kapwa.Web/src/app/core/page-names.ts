import { Injectable, signal } from '@angular/core';

/** What the records that pages have opened are called, by ID, so the header's trail can name the page that is open. */
@Injectable({ providedIn: 'root' })
export class PageNames {
  private readonly names = signal<ReadonlyMap<string, string>>(new Map());

  /** The name a page gave the record `id`, or null while no page has. */
  of(id: string): string | null {
    return this.names().get(id) ?? null;
  }

  set(id: string, name: string): void {
    if (this.names().get(id) !== name) {
      this.names.update((names) => new Map(names).set(id, name));
    }
  }
}
