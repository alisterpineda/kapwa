import { TestBed } from '@angular/core/testing';
import { HubConnectionBuilder, IRetryPolicy } from '@microsoft/signalr';
import { HUB_CONNECTION_BUILDER, LiveHub } from './live-hub';

/** A connection as SignalR would build it, with the starts and stops it was asked for. */
interface FakeConnection {
  url: string;
  starts: number;
  stops: number;
  retryPolicy: IRetryPolicy;
  reconnect(): void;
}

describe('LiveHub', () => {
  let hub: LiveHub;
  let connections: FakeConnection[];
  /** How many of the next starts are refused. */
  let refusals: number;
  let reconnects: number;

  function fakeBuilder(): HubConnectionBuilder {
    let url = '';
    let retryPolicy!: IRetryPolicy;
    const builder = {
      withUrl(to: string) {
        url = to;
        return builder;
      },
      withAutomaticReconnect(policy: IRetryPolicy) {
        retryPolicy = policy;
        return builder;
      },
      build() {
        const connection = {
          url,
          retryPolicy,
          starts: 0,
          stops: 0,
          reconnect: () => undefined as void,
          async start() {
            connection.starts++;
            if (refusals > 0) {
              refusals--;
              throw new Error('refused');
            }
          },
          async stop() {
            connection.stops++;
          },
          onreconnected(callback: () => void) {
            connection.reconnect = callback;
          },
        };
        connections.push(connection);
        return connection;
      },
    };
    return builder as unknown as HubConnectionBuilder;
  }

  beforeEach(() => {
    vi.useFakeTimers();
    connections = [];
    refusals = 0;
    reconnects = 0;
    TestBed.configureTestingModule({ providers: [{ provide: HUB_CONNECTION_BUILDER, useValue: fakeBuilder }] });
    hub = TestBed.inject(LiveHub);
    hub.reconnected.subscribe(() => reconnects++);
  });

  afterEach(() => vi.useRealTimers());

  it('opens one connection however often it is started, and the first opening is no reconnect', async () => {
    hub.start();
    hub.start();
    await vi.advanceTimersByTimeAsync(60000);

    expect(connections.map((c) => [c.url, c.starts])).toEqual([['/api/hubs/live', 1]]);
    expect(reconnects).toBe(0);
  });

  it('never gives up on a connection that dropped, and says when it is back', () => {
    hub.start();
    const [{ retryPolicy, reconnect }] = connections;
    const delayAfter = (previousRetryCount: number) =>
      retryPolicy.nextRetryDelayInMilliseconds({ previousRetryCount, elapsedMilliseconds: 0, retryReason: new Error('dropped') });
    expect(delayAfter(0)).toBe(0);
    expect(delayAfter(50)).toBe(30000);

    reconnect();
    expect(reconnects).toBe(1);
  });

  it('keeps trying a connection that could not be opened, and says when it has opened', async () => {
    refusals = 2;
    hub.start();
    await vi.advanceTimersByTimeAsync(0);
    const [connection] = connections;
    expect(connection.starts).toBe(1);

    await vi.advanceTimersByTimeAsync(2000);
    expect(connection.starts).toBe(2);
    expect(reconnects).toBe(0);

    await vi.advanceTimersByTimeAsync(10000);
    expect(connection.starts).toBe(3);
    expect(reconnects).toBe(1);

    await vi.advanceTimersByTimeAsync(60000);
    expect(connection.starts).toBe(3);
    expect(connections).toHaveLength(1);
  });

  it('stops trying once stopped, and opens a new connection when started again', async () => {
    refusals = 1;
    hub.start();
    await vi.advanceTimersByTimeAsync(0);

    await hub.stop();
    await vi.advanceTimersByTimeAsync(60000);
    expect(connections[0]).toMatchObject({ starts: 1, stops: 1 });
    expect(reconnects).toBe(0);

    hub.start();
    expect(connections).toHaveLength(2);
  });
});
