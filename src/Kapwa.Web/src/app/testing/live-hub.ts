import { Injectable } from '@angular/core';
import { Subject } from 'rxjs';
import { LiveHub } from '../core/live-hub';

/** Stands in for `LiveHub` in specs: it opens no connection, and a spec sends `reconnected` by hand. */
@Injectable()
export class FakeLiveHub {
  readonly reconnected = new Subject<void>();

  /** Whether the connection is wanted open. */
  open = false;

  start(): void {
    this.open = true;
  }

  async stop(): Promise<void> {
    this.open = false;
  }
}

/** Providers that swap the real hub for a `FakeLiveHub`, which `TestBed.inject(FakeLiveHub)` returns. */
export function provideFakeLiveHub() {
  return [FakeLiveHub, { provide: LiveHub, useExisting: FakeLiveHub }];
}
