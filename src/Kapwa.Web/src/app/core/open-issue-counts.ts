import { Injectable, computed, inject } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { EMPTY, catchError, of, switchMap } from 'rxjs';
import { ApiService } from './api.service';
import { IssueUpdates } from './issue-updates';
import { SessionService } from './session.service';

/** How many issues are open, read again each time the issues change. Only whoever reads everything is told. */
@Injectable({ providedIn: 'root' })
export class OpenIssueCounts {
  private readonly api = inject(ApiService);
  private readonly session = inject(SessionService);
  private readonly updates = inject(IssueUpdates);

  /** The last answer, or null until one arrives and for whoever does not read everything. A read that fails leaves it as it was. */
  readonly counts = toSignal(
    toObservable(computed(() => (this.session.readsAll() ? this.updates.version() : null))).pipe(
      switchMap((version) =>
        version === null ? of(null) : this.api.issueCounts().pipe(catchError(() => EMPTY)),
      ),
    ),
    { initialValue: null },
  );
}
