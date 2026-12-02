import { ElementRef, Signal, computed, effect, inject, signal } from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { HttpErrorResponse } from '@angular/common/http';
import { ActivatedRoute, ParamMap } from '@angular/router';
import { Observable, catchError, map, of, startWith, switchMap } from 'rxjs';
import { PageNames } from './page-names';

export type Loaded<T> = { status: 'loading' } | { status: 'missing' } | { status: 'ready'; value: T };

/**
 * Fetches again whenever `inputs` emits, dropping the answer to an earlier fetch. The state is
 * `loading` until a fetch answers, and `onError` turns a failed fetch into a state, so a later
 * emission still loads. Call it while the page is being constructed.
 */
export function loadOn<I, S>(
  inputs: Observable<I>,
  fetch: (input: I) => Observable<S>,
  onError: (error: unknown) => S,
  loading: S,
): Signal<S> {
  const state = signal<S>(loading);
  inputs
    .pipe(
      switchMap((input) =>
        fetch(input).pipe(
          catchError((error: unknown) => of(onError(error))),
          startWith(loading),
        ),
      ),
      takeUntilDestroyed(),
    )
    .subscribe((next) => state.set(next));
  return state.asReadonly();
}

/**
 * Loads a page's record again whenever the route's parameters change. A 404 gives `missing`;
 * any other failure leaves the page loading, so a later navigation still loads.
 * Call it while the page is being constructed.
 */
export function loadByRoute<T>(fetch: (params: ParamMap) => Observable<T>): Signal<Loaded<T>> {
  return loadOn<ParamMap, Loaded<T>>(
    inject(ActivatedRoute).paramMap,
    (params) => fetch(params).pipe(map((value): Loaded<T> => ({ status: 'ready', value }))),
    (error) => (error instanceof HttpErrorResponse && error.status === 404 ? { status: 'missing' } : { status: 'loading' }),
    { status: 'loading' },
  );
}

/** The loaded record, or null while the page is loading or the record is missing. */
export function readyValue<T>(state: Signal<Loaded<T>>): Signal<T | null> {
  return computed(() => {
    const current = state();
    return current.status === 'ready' ? current.value : null;
  });
}

/** Brings the element the URL fragment names into view once the page's record has rendered. */
export function scrollToFragmentWhenReady(state: Signal<Loaded<unknown>>): void {
  const host = inject<ElementRef<HTMLElement>>(ElementRef);
  const fragment = toSignal(inject(ActivatedRoute).fragment);
  effect(() => {
    const target = fragment();
    if (state().status !== 'ready' || !target) {
      return;
    }
    // The element exists only after the record is drawn.
    setTimeout(() => {
      host.nativeElement.querySelector(`#${CSS.escape(target)}`)?.scrollIntoView?.();
    });
  });
}

/** What the header's trail calls a record that could not be found. */
export const notFoundName = 'Not found';

/**
 * Tells the header's trail what the page's record is called once it has loaded, and that it was not found when it is
 * missing, so the trail never waits on a name that will not come. `idParam` is the route parameter holding the
 * record's ID. Call it while the page is being constructed.
 */
export function namePageWhenLoaded<T>(state: Signal<Loaded<T>>, idParam: string, name: (value: T) => string): void {
  const names = inject(PageNames);
  const params = toSignal(inject(ActivatedRoute).paramMap);
  effect(() => {
    const id = params()?.get(idParam);
    const current = state();
    if (!id || current.status === 'loading') {
      return;
    }
    names.set(id, current.status === 'ready' ? name(current.value) : notFoundName);
  });
}
