import { Injectable, InjectionToken, inject } from '@angular/core';
import { HubConnection, HubConnectionBuilder } from '@microsoft/signalr';
import { Observable, Subject } from 'rxjs';

/** How long to wait, in milliseconds, before each try at getting a connection. Every try after the last waits as long as it. */
const retryDelays = [0, 2000, 10000, 30000];

function retryDelay(earlierTries: number): number {
  return retryDelays[Math.min(earlierTries, retryDelays.length - 1)];
}

/** Makes the builder of the hub's connection. A token, so a spec can stand in for SignalR. */
export const HUB_CONNECTION_BUILDER = new InjectionToken<() => HubConnectionBuilder>('HUB_CONNECTION_BUILDER', {
  providedIn: 'root',
  factory: () => () => new HubConnectionBuilder(),
});

/**
 * The connection to the API's live hub, and the only place that talks to SignalR. A connection that drops, or that
 * could not be opened, is tried again until `stop()`.
 */
@Injectable({ providedIn: 'root' })
export class LiveHub {
  private readonly builder = inject(HUB_CONNECTION_BUILDER);
  private connection: HubConnection | null = null;
  /** The wait before the next try at opening a connection that has never opened. */
  private retry: ReturnType<typeof setTimeout> | undefined;
  private readonly connects = new Subject<void>();
  private readonly reconnects = new Subject<void>();
  private readonly issueChanges = new Subject<void>();

  /** A connection opened, whether for the first time or after a drop. */
  readonly connected: Observable<void> = this.connects.asObservable();

  /** The connection came back after a drop, or opened after failing to. */
  readonly reconnected: Observable<void> = this.reconnects.asObservable();

  /** A check changed the list of issues. Only the tabs of whoever reads everything are told. */
  readonly issuesChanged: Observable<void> = this.issueChanges.asObservable();

  /** Opens the connection. Does nothing while one is open or being tried. */
  start(): void {
    if (this.connection) {
      return;
    }
    const connection = this.builder()
      .withUrl('/api/hubs/live')
      // Never gives up: an API that is away for a while must not leave the tab deaf until it is reloaded.
      .withAutomaticReconnect({
        nextRetryDelayInMilliseconds: ({ previousRetryCount }) => retryDelay(previousRetryCount),
      })
      .build();
    connection.onreconnected(() => {
      this.connects.next();
      this.reconnects.next();
    });
    connection.on('issuesChanged', () => this.issueChanges.next());
    this.connection = connection;
    void this.open(connection, 0);
  }

  /** Closes the connection and stops trying for one. Does nothing when there is none. */
  async stop(): Promise<void> {
    const connection = this.connection;
    this.connection = null;
    clearTimeout(this.retry);
    await connection?.stop();
  }

  /** Opens `connection`, trying again after a wait for as long as it is the one wanted. SignalR retries only drops. */
  private async open(connection: HubConnection, earlierTries: number): Promise<void> {
    try {
      await connection.start();
    } catch {
      if (this.connection === connection) {
        this.retry = setTimeout(() => void this.open(connection, earlierTries + 1), retryDelay(earlierTries + 1));
      }
      return;
    }
    if (this.connection !== connection) {
      return;
    }
    this.connects.next();
    if (earlierTries > 0) {
      this.reconnects.next();
    }
  }
}
