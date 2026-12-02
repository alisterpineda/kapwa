import { Component, inject } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { HttpErrorResponse } from '@angular/common/http';
import { ActivatedRoute, ParamMap, Router, RouterLink } from '@angular/router';
import { Subject, combineLatest, map, of, startWith, switchMap } from 'rxjs';
import { ApiService } from '../core/api.service';
import { loadOn } from '../core/route-load';
import { SearchResult } from '../core/models';
import { sexLabel } from '../core/labels';

type SearchState =
  | { status: 'idle' }
  | { status: 'loading' }
  | { status: 'failed'; message: string }
  | { status: 'ready'; result: SearchResult };

@Component({
  imports: [RouterLink],
  template: `
    <h1>Search</h1>
    <form (submit)="submit($event, box.value)">
      <label for="person-search">Search persons by name</label>
      <input #box id="person-search" type="search" name="q" [value]="query()" />
      <button type="submit">Search</button>
    </form>
    @let current = state();
    @switch (current.status) {
      @case ('failed') {
        <p role="alert">{{ current.message }}</p>
      }
      @case ('ready') {
        @if (current.result.results.length === 0) {
          <p>No persons match.</p>
        } @else {
          <ul>
            @for (hit of current.result.results; track hit.id) {
              <li>
                <a [routerLink]="['/trees', treeId(), 'persons', hit.id]">{{ hit.untrusted.nameAsWritten ?? 'Unnamed person' }}</a>
                @if (hit.untrusted.writtenAs) {
                  <span class="written-as">, written "{{ hit.untrusted.writtenAs }}" in {{ hit.untrusted.writtenInSourceTitle }}</span>
                }
                <span class="muted">{{ sexLabel(hit.sex) }}</span>
              </li>
            }
          </ul>
        }
        @if (current.result.truncated) {
          <p>More matches than shown. Narrow the search.</p>
        }
      }
    }
  `,
})
export class SearchPage {
  protected readonly sexLabel = sexLabel;
  private readonly api = inject(ApiService);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  private readonly params = toSignal(this.route.paramMap);
  private readonly queryParams = toSignal(this.route.queryParamMap);

  protected readonly treeId = () => this.params()?.get('treeId') ?? '';
  protected readonly query = () => this.queryParams()?.get('q') ?? '';

  /** Fires when the text already in the URL is submitted again, which the router ignores. */
  private readonly resubmitted = new Subject<void>();

  protected readonly state = loadOn<[ParamMap, ParamMap], SearchState>(
    this.resubmitted.pipe(
      startWith(undefined),
      switchMap(() => combineLatest([this.route.paramMap, this.route.queryParamMap])),
    ),
    ([params, query]) => {
      const q = query.get('q');
      return q === null
        ? of<SearchState>({ status: 'idle' })
        : this.api.search(params.get('treeId') ?? '', q).pipe(map((result): SearchState => ({ status: 'ready', result })));
    },
    (error) => {
      if (error instanceof HttpErrorResponse && error.status === 404) {
        return { status: 'failed', message: 'No such tree.' };
      }
      return error instanceof HttpErrorResponse && error.status === 400 && typeof error.error?.message === 'string'
        ? { status: 'failed', message: error.error.message }
        : { status: 'failed', message: 'The search failed. Try again.' };
    },
    { status: 'loading' },
  );

  protected submit(event: Event, text: string): void {
    event.preventDefault();
    if (this.queryParams()?.get('q') === text) {
      this.resubmitted.next();
      return;
    }
    void this.router.navigate(['/trees', this.treeId()], { queryParams: { q: text } });
  }
}
