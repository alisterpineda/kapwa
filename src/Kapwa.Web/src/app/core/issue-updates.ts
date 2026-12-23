import { Injectable, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { merge } from 'rxjs';
import { LiveHub } from './live-hub';

/** When to read what is shown of the issues again. */
@Injectable({ providedIn: 'root' })
export class IssueUpdates {
  private readonly changes = signal(0);

  /** Goes up each time the issues may have changed. */
  readonly version = this.changes.asReadonly();

  constructor() {
    const hub = inject(LiveHub);
    // A message sent while there was no connection is not sent again, so each connection counts as a change: what is
    // shown may have been read before it opened.
    merge(hub.issuesChanged, hub.connected)
      .pipe(takeUntilDestroyed())
      .subscribe(() => this.bump());
  }

  /** Says the issues may have changed, as an action on them does, which sends no message. */
  bump(): void {
    this.changes.update((n) => n + 1);
  }
}
