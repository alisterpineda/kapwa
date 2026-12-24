import { Signal, computed, signal } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { EMPTY, Observable, catchError, distinctUntilChanged, map, of, startWith, switchMap, tap } from 'rxjs';

export type ListParams = Record<string, string | string[]>;

/** A list as it was last read, or that it could not be, with the parameters it was asked for with. */
export type LoadedList<R> = { result: R; failed: false; params: ListParams } | { result: null; failed: true; params: ListParams };

export interface ListLoaderConfig<R> {
  params: () => ListParams;
  load: (params: ListParams) => Observable<R>;
  /** Told of a refused read; true when it has changed the parameters instead, so the list on screen stays until they load. */
  recover?: (error: unknown) => boolean;
}

export interface ListLoader<R> {
  /**
   * Undefined until the first read answers. After that the last list stays until the next one arrives, except after a
   * failed read: the next one starts from undefined again.
   */
  loaded: Signal<LoadedList<R> | undefined>;
  /** Whether the list on screen is the one the parameters ask for now. */
  current: Signal<boolean>;
  /** Reads the list again with the same parameters. */
  reload: () => void;
}

/** Loads the list a page's parameters ask for, each time they change and when told to. A newer read drops an older one. */
export function createListLoader<R>(config: ListLoaderConfig<R>): ListLoader<R> {
  const reloads = signal(0);
  let failed = false;
  const loaded = toSignal(
    toObservable(computed(() => ({ params: config.params(), reload: reloads() }))).pipe(
      distinctUntilChanged((a, b) => JSON.stringify(a) === JSON.stringify(b)),
      switchMap(({ params }) => {
        const read = config.load(params).pipe(
          map((result): LoadedList<R> => ({ result, failed: false, params })),
          catchError((error: unknown) => (config.recover?.(error) ? EMPTY : of<LoadedList<R>>({ result: null, failed: true, params }))),
        );
        return failed ? read.pipe(startWith(undefined)) : read;
      }),
      tap((list) => (failed = list?.failed === true)),
    ),
  );
  return {
    loaded,
    current: computed(() => {
      const list = loaded();
      return list?.failed === false && JSON.stringify(list.params) === JSON.stringify(config.params());
    }),
    reload: () => reloads.update((n) => n + 1),
  };
}
