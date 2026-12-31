import { ElementRef, Signal, computed, effect, inject, signal } from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { HttpErrorResponse } from '@angular/common/http';
import { ActivatedRoute, ParamMap } from '@angular/router';
import { BehaviorSubject, EMPTY, Observable, catchError, map, merge, of, startWith, switchMap, tap } from 'rxjs';
import { KeptRecords } from './kept-records';
import { PageNames } from './page-names';

export type Loaded<T> =
  | { status: 'loading' }
  | { status: 'missing' }
  | { status: 'failed' }
  | { status: 'ready'; value: T };

/** Whether a request failed because what it asked for is not there. */
export function isNotFound(error: unknown): boolean {
  return error instanceof HttpErrorResponse && error.status === 404;
}

/** The state a failed fetch leaves: `missing` for a 404, `failed` for anything else. */
export function failedLoad(error: unknown): { status: 'missing' } | { status: 'failed' } {
  return isNotFound(error) ? { status: 'missing' } : { status: 'failed' };
}

/**
 * Fetches again whenever `inputs` emits, dropping the answer to an earlier fetch. The state is
 * `loading` until a fetch answers, and `onError` turns a failed fetch into a state, so a later
 * emission still loads. An input that `quiet` says yes to, given the state there is, keeps that state until its
 * fetch answers, with no `loading` in between. Call it while the page is being constructed.
 */
export function loadOn<I, S>(
  inputs: Observable<I>,
  fetch: (input: I) => Observable<S>,
  onError: (error: unknown) => S,
  loading: S,
  quiet?: (input: I, current: S) => boolean,
): Signal<S> {
  const state = signal<S>(loading);
  inputs
    .pipe(
      switchMap((input) => {
        const load = fetch(input).pipe(catchError((error: unknown) => of(onError(error))));
        return quiet?.(input, state()) ? load : load.pipe(startWith(loading));
      }),
      takeUntilDestroyed(),
    )
    .subscribe((next) => state.set(next));
  return state.asReadonly();
}

/**
 * Loads a page's record again whenever the route's parameters change. A 404 gives `missing` and
 * any other failure gives `failed`; a later navigation still loads.
 * Each emission of `again` fetches once more with the current route parameters. A record that is showing is replaced
 * only when the answer arrives, with no `loading` state in between, so the page stays drawn; otherwise, as after a
 * failure, the state is `loading` until then.
 * Call it while the page is being constructed.
 */
export function loadByRoute<T>(
  fetch: (params: ParamMap) => Observable<T>,
  again?: Observable<unknown>,
): Signal<Loaded<T>> {
  const route = inject(ActivatedRoute);
  return loadOn<{ params: ParamMap; quiet: boolean }, Loaded<T>>(
    merge(
      route.paramMap.pipe(map((params) => ({ params, quiet: false }))),
      (again ?? EMPTY).pipe(map(() => ({ params: route.snapshot.paramMap, quiet: true }))),
    ),
    ({ params }) => fetch(params).pipe(map((value): Loaded<T> => ({ status: 'ready', value }))),
    failedLoad,
    { status: 'loading' },
    ({ quiet }, current) => quiet && current.status === 'ready',
  );
}

/**
 * Loads what a page without a record shows, as the page opens and each time `reload` is called, with `loading` in
 * between. Call it while the page is being constructed.
 */
export function loadOnOpen<T>(fetch: () => Observable<T>): { state: Signal<Loaded<T>>; reload: () => void } {
  const asked = new BehaviorSubject<void>(undefined);
  const state = loadOn<void, Loaded<T>>(
    asked,
    () => fetch().pipe(map((value): Loaded<T> => ({ status: 'ready', value }))),
    () => ({ status: 'failed' }),
    { status: 'loading' },
  );
  return { state, reload: () => asked.next() };
}

/**
 * Loads a page's record as `loadByRoute` does, for a kind whose records can be merged: the ID of a merged one answers
 * with the record kept, and `goToKept` then takes the address there. `idParam` is the route parameter holding the ID.
 */
export function loadMergeableByRoute<T extends { id: string }>(
  idParam: string,
  fetch: (id: string) => Observable<T>,
  goToKept: (keptId: string) => void,
  again?: Observable<unknown>,
): Signal<Loaded<T>> {
  const kept = inject(KeptRecords);
  return loadByRoute((params) => {
    const requested = params.get(idParam) ?? '';
    return fetch(requested).pipe(
      tap((record) => {
        if (record.id !== requested) {
          kept.rereadPins();
          goToKept(record.id);
        }
      }),
    );
  }, again);
}

/** The loaded record, or null when there is none: while the page is loading, and when the record is missing or could not be loaded. */
export function readyValue<T>(state: Signal<Loaded<T>>): Signal<T | null> {
  return computed(() => {
    const current = state();
    return current.status === 'ready' ? current.value : null;
  });
}

/** The record a page is of and the one chosen on it, by their IDs. */
export interface Pair {
  id: string;
  chosenId: string;
}

/**
 * The record of the address and the one chosen beside it, whose ID the query holds as `chosenParam`. Null while none is
 * chosen, and until the record of the address, whose ID is the parameter `idParam`, is the one loaded. Call it while the
 * page is being constructed.
 */
export function pairInAddress(record: Signal<{ id: string } | null>, idParam: string, chosenParam: string): Signal<Pair | null> {
  const route = inject(ActivatedRoute);
  const params = toSignal(route.paramMap, { requireSync: true });
  const query = toSignal(route.queryParamMap, { requireSync: true });
  return computed(
    () => {
      const id = record()?.id;
      const chosenId = query().get(chosenParam);
      return id && chosenId && id === params().get(idParam) ? { id, chosenId } : null;
    },
    { equal: (a, b) => a?.id === b?.id && a?.chosenId === b?.chosenId },
  );
}

/**
 * Brings the element the URL fragment names into view once the page's record has rendered. It does so once for each
 * load that showed `loading` and each change of fragment, so a record loaded again in place leaves the page where the
 * user scrolled it.
 */
export function scrollToFragmentWhenReady(state: Signal<Loaded<unknown>>): void {
  const host = inject<ElementRef<HTMLElement>>(ElementRef);
  const fragment = toSignal(inject(ActivatedRoute).fragment);
  let shown: string | null = null;
  effect(() => {
    const target = fragment();
    if (state().status !== 'ready') {
      shown = null;
      return;
    }
    if (!target || target === shown) {
      return;
    }
    shown = target;
    // The element exists only after the record is drawn.
    setTimeout(() => {
      host.nativeElement.querySelector(`#${CSS.escape(target)}`)?.scrollIntoView?.();
    });
  });
}

/** What the header's trail calls a record that could not be found, and one that could not be loaded. */
export const notFoundName = 'Not found';
export const notLoadedName = 'Could not load';

/**
 * Tells the header's trail what the page's record is called once it has loaded, and that it was not found or could not
 * be loaded otherwise, so the trail never waits on a name that will not come. `idParam` is the route parameter holding the
 * record's ID. `tab` is what the browser tab calls the record, for one whose name alone would not tell its tab from
 * another's. Call it while the page is being constructed.
 */
export function namePageWhenLoaded<T>(
  state: Signal<Loaded<T>>,
  idParam: string,
  name: (value: T) => string,
  tab: (value: T) => string = name,
): void {
  const names = inject(PageNames);
  const params = toSignal(inject(ActivatedRoute).paramMap);
  effect(() => {
    const id = params()?.get(idParam);
    const current = state();
    if (!id || current.status === 'loading') {
      return;
    }
    if (current.status === 'ready') {
      names.set(id, name(current.value), tab(current.value));
    } else {
      names.set(id, current.status === 'missing' ? notFoundName : notLoadedName);
    }
  });
}
