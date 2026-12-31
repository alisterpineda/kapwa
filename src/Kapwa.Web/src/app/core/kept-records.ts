import { Injectable, Signal, computed, effect, inject, signal, untracked } from '@angular/core';
import { EMPTY, Observable, Subject, catchError, concatMap, defer, of, tap } from 'rxjs';
import { writeMessage } from './edit.service';
import { NamedRecordView, OpenedRecordView, PageRecordType, RecordRef } from './models';
import { AccountRecords, BrowserRecords, RecordStore, sameRecord } from './record-stores';
import { SessionService } from './session.service';
import { Toasts } from './toasts';

/** A record the reader pinned or unpinned, which shows at once. `kept` says that it went through, before the pins were read. */
interface PinChange {
  who: string;
  record: RecordRef;
  pinned: boolean;
  kept: boolean;
}

/**
 * The records the reader last opened and those they have pinned, on their account or, for a shared password's session, in
 * this browser. With no session there are none, and nothing is asked or kept.
 */
@Injectable({ providedIn: 'root' })
export class KeptRecords {
  private readonly session = inject(SessionService);
  private readonly toasts = inject(Toasts);
  private readonly account = inject(AccountRecords);
  private readonly browser = inject(BrowserRecords);

  /** Whose records they are, or null with no session. */
  private readonly who = computed(() => {
    const user = this.session.user();
    return user && (user.userId ?? 'shared password');
  });

  /** The pins as last read and whose they are, with the changes that went through since. */
  private readonly known = signal<{ who: string; pins: RecordRef[] } | null>(null);
  private readonly changes = signal<PinChange[]>([]);
  private readonly changesHere = computed(() => this.changes().filter((change) => change.who === this.who()));

  /** The reader's pins, newest first, or null until they are read. */
  readonly pins = computed<RecordRef[] | null>(() => {
    const known = this.known();
    return known && known.who === this.who() ? this.changesHere().reduce(changed, known.pins) : null;
  });

  /** What is read and changed of the pins, one after another, so that no answer is from before a change it follows. */
  private readonly turns = new Subject<Observable<unknown>>();
  private reading: string | null = null;

  constructor() {
    this.turns.pipe(concatMap((turn) => turn.pipe(catchError(() => EMPTY)))).subscribe();
  }

  isPinned(type: PageRecordType, id: string): boolean {
    const record = { type, id };
    const last = this.changesHere().filter((change) => sameRecord(change.record, record)).at(-1);
    return last?.pinned ?? this.pins()?.some((pin) => sameRecord(pin, record)) ?? false;
  }

  /** Reads which records are pinned, unless that is known or being read. A read that fails is made again when next asked. */
  readPins(): void {
    const who = this.who();
    if (who === null || this.reading === who || this.pins() !== null) {
      return;
    }
    this.reading = who;
    const done = () => {
      if (this.reading === who) {
        this.reading = null;
      }
    };
    this.loadPins().subscribe({ error: done, complete: done });
  }

  /** Reads the pins again when they are known, since a merge has a pin lead to another record than it did. */
  rereadPins(): void {
    if (this.pins() !== null) {
      this.loadPins().subscribe({ error: () => undefined });
    }
  }

  /** The reader's pins as they are called now, newest first. */
  loadPins(): Observable<NamedRecordView[]> {
    return this.inTurn<NamedRecordView[]>(
      (store, who) =>
        store.pins().pipe(
          tap((pins) => {
            this.known.set({ who, pins });
            // What went through before this read is in its answer.
            this.changes.update((changes) => changes.filter((change) => !(change.kept && change.who === who)));
          }),
        ),
      [],
    );
  }

  /** The records the reader last opened, newest first. */
  recent(): Observable<OpenedRecordView[]> {
    return defer(() => this.store()?.recent() ?? of([]));
  }

  pin(type: PageRecordType, id: string): void {
    this.change({ type, id }, true);
  }

  unpin(type: PageRecordType, id: string): void {
    this.change({ type, id }, false);
  }

  /** Says that the reader opened the record. Nothing is said to them of whether that was kept. */
  opened(type: PageRecordType, id: string): void {
    this.store()
      ?.open({ type, id })
      .subscribe({ error: () => undefined });
  }

  /** Shows the change at once, and takes it back with a notice when it is refused. */
  private change(record: RecordRef, pinned: boolean): void {
    const who = this.who();
    if (who === null) {
      return;
    }
    const change: PinChange = { who, record, pinned, kept: false };
    this.changes.update((changes) => [...changes, change]);
    this.inTurn<void>((store) => (pinned ? store.pin(record) : store.unpin(record)), undefined).subscribe({
      next: () => this.settle(change),
      // Settled by now, unless another user signed in before its turn came.
      complete: () => this.drop(change),
      error: (error: unknown) => {
        this.drop(change);
        this.toasts.error(`Could not ${pinned ? 'pin' : 'unpin'} the record`, writeMessage(error));
      },
    });
  }

  /** Counts a change that went through among the pins as read, or holds it until they are. */
  private settle(change: PinChange): void {
    const known = this.known();
    if (known?.who === change.who) {
      this.known.set({ ...known, pins: changed(known.pins, change) });
    } else {
      this.changes.update((changes) => changes.map((other) => (other === change ? { ...change, kept: true } : other)));
    }
  }

  private drop(change: PinChange): void {
    this.changes.update((changes) => changes.filter((other) => other !== change));
  }

  private store(): RecordStore | null {
    const user = this.session.user();
    return user && (user.userId ? this.account : this.browser);
  }

  /** Runs the work once what was asked before it is done, for the reader there is now; `nothing` is the answer with no session. */
  private inTurn<T>(work: (store: RecordStore, who: string) => Observable<T>, nothing: T): Observable<T> {
    return new Observable<T>((subscriber) => {
      const who = this.who();
      const store = this.store();
      if (who === null || !store) {
        subscriber.next(nothing);
        subscriber.complete();
        return;
      }
      // Another user may have signed in by the time its turn comes.
      this.turns.next(defer(() => (this.who() === who ? work(store, who) : EMPTY)).pipe(tap(subscriber)));
    });
  }
}

/** The pins with the change made. One that is pinned already keeps its place. */
function changed(pins: RecordRef[], { record, pinned }: PinChange): RecordRef[] {
  const has = pins.some((pin) => sameRecord(pin, record));
  if (pinned) {
    return has ? pins : [record, ...pins];
  }
  return has ? pins.filter((pin) => !sameRecord(pin, record)) : pins;
}

/**
 * Says that a page's record was opened each time another one's `id` arrives, and not when the same one is read again.
 * Call it while the page is being constructed.
 */
export function rememberOpened(type: PageRecordType, id: Signal<string | null>): void {
  const kept = inject(KeptRecords);
  let last: string | null = null;
  effect(() => {
    const opened = id();
    if (opened !== null && opened !== last) {
      last = opened;
      untracked(() => kept.opened(type, opened));
    }
  });
}
