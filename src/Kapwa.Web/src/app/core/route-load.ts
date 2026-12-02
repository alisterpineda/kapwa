import { ElementRef, Signal, effect, inject, signal } from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { HttpErrorResponse } from '@angular/common/http';
import { ActivatedRoute, ParamMap } from '@angular/router';
import { Observable, catchError, map, of, startWith, switchMap } from 'rxjs';

export type Loaded<T> = { status: 'loading' } | { status: 'missing' } | { status: 'ready'; value: T };

/**
 * Loads a page's record again whenever the route's parameters change. A 404 gives `missing`;
 * any other failure leaves the page loading, so a later navigation still loads.
 * Call it while the page is being constructed.
 */
export function loadByRoute<T>(fetch: (params: ParamMap) => Observable<T>): Signal<Loaded<T>> {
  const state = signal<Loaded<T>>({ status: 'loading' });
  inject(ActivatedRoute)
    .paramMap.pipe(
      switchMap((params) =>
        fetch(params).pipe(
          map((value): Loaded<T> => ({ status: 'ready', value })),
          catchError((error: unknown) =>
            of<Loaded<T>>(
              error instanceof HttpErrorResponse && error.status === 404 ? { status: 'missing' } : { status: 'loading' },
            ),
          ),
          startWith<Loaded<T>>({ status: 'loading' }),
        ),
      ),
      takeUntilDestroyed(),
    )
    .subscribe((next) => state.set(next));
  return state.asReadonly();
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
