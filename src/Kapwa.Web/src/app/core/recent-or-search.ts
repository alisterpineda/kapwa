import { signal } from '@angular/core';
import { Observable, Subscription } from 'rxjs';

/**
 * The list a page of one kind of record shows: the records added last, or the ones a search found. `fetch` gets the
 * text searched for, or null for the records added last. A new request drops the one still open.
 */
export class RecentOrSearch<T> {
  private request: Subscription | null = null;

  /** The text the list answers, or null when it is the records added last. */
  readonly query = signal<string | null>(null);
  /** The list, or null until it arrives and after it failed. */
  readonly found = signal<T | null>(null);
  readonly failed = signal(false);

  constructor(private readonly fetch: (q: string | null) => Observable<T>) {
    this.load(null);
  }

  /** Searches for the text. Blank text brings back the records added last. */
  search(text: string): void {
    const q = text.trim();
    this.load(q === '' ? null : q);
  }

  /** Asks again for what the list answers now, as after a change to one of its records. */
  reload(): void {
    this.load(this.query());
  }

  /** Drops the request still open. */
  cancel(): void {
    this.request?.unsubscribe();
    this.request = null;
  }

  private load(q: string | null): void {
    this.cancel();
    this.failed.set(false);
    this.request = this.fetch(q).subscribe({
      next: (result) => {
        this.query.set(q);
        this.found.set(result);
      },
      error: () => {
        this.query.set(q);
        this.found.set(null);
        this.failed.set(true);
      },
    });
  }
}
