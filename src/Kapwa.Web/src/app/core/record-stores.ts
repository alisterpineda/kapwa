import { Injectable, inject } from '@angular/core';
import { Observable, catchError, defer, map, of, switchMap, tap, throwError } from 'rxjs';
import { ApiService } from './api.service';
import { guid } from './browser-self';
import { EditService } from './edit.service';
import { AskedRecordView, NamedRecordView, OpenedRecordView, RecordRef } from './models';
import { BrowserRefusal, keepPreference, readPreference } from './preferences';
import { recordPages } from './record-kinds';

/** Where a reader's opened and pinned records are kept, each list newest first. */
export interface RecordStore {
  recent(): Observable<OpenedRecordView[]>;
  pins(): Observable<NamedRecordView[]>;
  open(record: RecordRef): Observable<void>;
  pin(record: RecordRef): Observable<void>;
  unpin(record: RecordRef): Observable<void>;
}

/** On the account of the signed-in user, where every device finds them. */
@Injectable({ providedIn: 'root' })
export class AccountRecords implements RecordStore {
  private readonly api = inject(ApiService);
  private readonly edit = inject(EditService);

  recent(): Observable<OpenedRecordView[]> {
    return this.api.recentRecords().pipe(map(({ records }) => records));
  }

  pins(): Observable<NamedRecordView[]> {
    return this.api.pinnedRecords().pipe(map(({ records }) => records));
  }

  open(record: RecordRef): Observable<void> {
    return this.edit.openRecord(record);
  }

  pin(record: RecordRef): Observable<void> {
    return this.edit.pinRecord(record);
  }

  unpin(record: RecordRef): Observable<void> {
    return this.edit.unpinRecord(record);
  }
}

const pinsKey = 'kapwa.pins';
const recentKey = 'kapwa.recent';
// As many as the server keeps for an account.
const maxPins = 50;
const maxRecent = 20;

type OpenedRef = RecordRef & { openedAt: string };

export function sameRecord(one: RecordRef, other: RecordRef): boolean {
  return one.type === other.type && one.id === other.id;
}

/**
 * In this browser, for someone signed in with a shared password, whose session has no account to keep them on. Only which
 * records they are is kept here: the server says what they are called now, and leaves out those the reader cannot read.
 */
@Injectable({ providedIn: 'root' })
export class BrowserRecords implements RecordStore {
  private readonly api = inject(ApiService);
  /** The pins the server left out when it last named them. They stay, since a record can be hidden for a while. */
  private hidden: RecordRef[] = [];

  recent(): Observable<OpenedRecordView[]> {
    return defer(() => {
      const opened = read(recentKey, isOpened);
      return this.named(recentKey, opened, isOpened).pipe(
        map((records) =>
          records.map(({ from, ...record }) => ({ ...record, openedAt: opened.find((kept) => leadsTo(kept, { ...record, from }))!.openedAt })),
        ),
      );
    });
  }

  pins(): Observable<NamedRecordView[]> {
    return defer(() => {
      const pinned = read(pinsKey, isRef);
      return this.named(pinsKey, pinned, isRef).pipe(
        tap((records) => (this.hidden = pinned.filter((kept) => !records.some((record) => leadsTo(kept, record))))),
        map((records) => records.map(({ from: _, ...record }) => record)),
      );
    });
  }

  open({ type, id }: RecordRef): Observable<void> {
    return defer(() => {
      const others = read(recentKey, isOpened).filter((kept) => !sameRecord(kept, { type, id }));
      return keep(recentKey, [{ type, id, openedAt: new Date().toISOString() }, ...others].slice(0, maxRecent));
    });
  }

  pin({ type, id }: RecordRef): Observable<void> {
    return defer(() => {
      const pinned = read(pinsKey, isRef);
      if (pinned.some((kept) => sameRecord(kept, { type, id }))) {
        return of(undefined);
      }
      if (pinned.length >= maxPins) {
        const spare = pinned.filter((kept) => this.hidden.some((record) => sameRecord(record, kept))).at(-1);
        if (!spare) {
          return throwError(() => new BrowserRefusal(`You have ${maxPins} pins, the most there can be. Unpin a record to pin another.`));
        }
        pinned.splice(pinned.indexOf(spare), 1);
      }
      return keep(pinsKey, [{ type, id }, ...pinned]);
    });
  }

  unpin(record: RecordRef): Observable<void> {
    return defer(() => this.named(pinsKey, read(pinsKey, isRef), isRef)).pipe(
      switchMap((named) => {
        // What it was pinned under may have been merged into it since the pins were last read, and it into another.
        const id = named.find((other) => leadsTo(record, other))?.id ?? record.id;
        return keep(
          pinsKey,
          read(pinsKey, isRef).filter((kept) => !sameRecord(kept, { type: record.type, id })),
        );
      }),
    );
  }

  /**
   * What the records kept under the key are called. A record merged since is then kept by the ID of the one it leads to,
   * so that what is shown is what is kept.
   */
  private named<T extends RecordRef>(key: string, records: T[], valid: (kept: unknown) => kept is T): Observable<AskedRecordView[]> {
    if (records.length === 0) {
      return of([]);
    }
    return this.api.namedRecords(records).pipe(
      switchMap(({ records: named }) => {
        const led = read(key, valid).map((kept) => ({ ...kept, id: named.find((record) => leadsTo(kept, record))?.id ?? kept.id }));
        const once = led.filter((kept, at) => led.findIndex((other) => sameRecord(other, kept)) === at);
        // Left as they were, they lead to the same records.
        return keep(key, once).pipe(
          catchError(() => of(undefined)),
          map(() => named),
        );
      }),
    );
  }
}

/** Whether the server answered for the kept record with this one. */
function leadsTo(kept: RecordRef, record: AskedRecordView): boolean {
  return kept.type === record.type && record.from.includes(kept.id);
}

/** The records kept under the key, or none when what is there is no such list. */
function read<T extends RecordRef>(key: string, valid: (kept: unknown) => kept is T): T[] {
  try {
    const kept: unknown = JSON.parse(readPreference(key) ?? '[]');
    return Array.isArray(kept) && kept.every(valid) ? kept : [];
  } catch {
    return [];
  }
}

/** Keeps the records under the key in place of those before, and fails when the browser did not. */
function keep(key: string, records: RecordRef[]): Observable<void> {
  return keepPreference(key, records.length > 0 ? JSON.stringify(records) : null, 'it');
}

function isRef(kept: unknown): kept is RecordRef {
  const { type, id } = (kept ?? {}) as Partial<Record<keyof RecordRef, unknown>>;
  return typeof type === 'string' && Object.hasOwn(recordPages, type) && typeof id === 'string' && guid.test(id);
}

function isOpened(kept: unknown): kept is OpenedRef {
  return isRef(kept) && !Number.isNaN(Date.parse((kept as Partial<OpenedRef>).openedAt ?? ''));
}
