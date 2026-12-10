import { signal } from '@angular/core';
import { Observable, Subscription } from 'rxjs';
import { ApiService } from '../core/api.service';
import { SearchHit } from '../core/models';

/** A search run as the user types, and what it found. A new search drops the one still open. */
export class TypedSearch<T> {
  private request: Subscription | null = null;
  private timer: ReturnType<typeof setTimeout> | null = null;

  /** The hits of the last search, or null before the first one answers. */
  readonly hits = signal<T[] | null>(null);
  /** The trimmed text the hits answer, which lags what is typed until the next search answers. */
  readonly answered = signal<string | null>(null);
  readonly truncated = signal(false);
  readonly failed = signal(false);

  constructor(private readonly find: (q: string) => Observable<{ results: T[]; truncated: boolean }>) {}

  /** Searches for the text, unless it is blank. The event, when there is one, is the Enter that must not submit the form around the picker. */
  run(event: Event | null, text: string): void {
    event?.preventDefault();
    const q = text.trim();
    if (q === '') {
      return;
    }
    this.request?.unsubscribe();
    this.failed.set(false);
    this.request = this.find(q).subscribe({
      next: (result) => {
        this.hits.set(result.results);
        this.answered.set(q);
        this.truncated.set(result.truncated);
      },
      error: () => this.failed.set(true),
    });
  }

  /**
   * Searches for the text once 250 ms pass with no further call. Under two characters, trimmed, it searches nothing,
   * drops any search still open and clears the hits. A new call replaces the one waiting and the one in flight.
   */
  runSoon(text: string): void {
    this.cancel();
    const q = text.trim();
    if (q.length < 2) {
      this.hits.set(null);
      this.answered.set(null);
      this.truncated.set(false);
      return;
    }
    this.timer = setTimeout(() => {
      this.timer = null;
      this.run(null, q);
    }, 250);
  }

  /** Drops any search still open and forgets what the last one found. */
  clear(): void {
    this.cancel();
    this.hits.set(null);
    this.answered.set(null);
    this.truncated.set(false);
    this.failed.set(false);
  }

  /** Drops the search waiting for its pause and the one in flight. */
  cancel(): void {
    if (this.timer !== null) {
      clearTimeout(this.timer);
      this.timer = null;
    }
    this.request?.unsubscribe();
    this.request = null;
  }
}

/** The search a picker runs for records of one kind. */
export class PickerSearch extends TypedSearch<SearchHit> {
  constructor(api: ApiService, kind: 'person' | 'place' | 'source' | 'repository') {
    super((q) => api.search(q, kind));
  }
}
