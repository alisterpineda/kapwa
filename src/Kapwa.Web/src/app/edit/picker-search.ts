import { signal } from '@angular/core';
import { Subscription } from 'rxjs';
import { ApiService } from '../core/api.service';
import { SearchHit } from '../core/models';

/** The search a picker runs for records of one kind, and what it found. A new search drops the one still open. */
export class PickerSearch {
  private request: Subscription | null = null;

  /** The hits of the last search, or null before the first one answers. */
  readonly hits = signal<SearchHit[] | null>(null);
  readonly truncated = signal(false);
  readonly failed = signal(false);

  constructor(
    private readonly api: ApiService,
    private readonly kind: 'person' | 'place' | 'source',
  ) {}

  /** Searches for the text, unless it is blank. The event, when there is one, is the Enter that must not submit the form around the picker. */
  run(event: Event | null, text: string): void {
    event?.preventDefault();
    const q = text.trim();
    if (q === '') {
      return;
    }
    this.request?.unsubscribe();
    this.failed.set(false);
    this.request = this.api.search(q, this.kind).subscribe({
      next: (result) => {
        this.hits.set(result.results);
        this.truncated.set(result.truncated);
      },
      error: () => this.failed.set(true),
    });
  }
}
