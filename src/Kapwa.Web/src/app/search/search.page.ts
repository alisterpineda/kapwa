import { Component, inject } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { ActivatedRoute, ParamMap, RouterLink } from '@angular/router';
import { map, of, startWith, switchMap } from 'rxjs';
import { HlmAlert } from '@spartan-ng/helm/alert';
import { HlmCardImports } from '@spartan-ng/helm/card';
import { ApiService } from '../core/api.service';
import { loadOn } from '../core/route-load';
import { serverMessage } from '../core/server-message';
import { SearchResult } from '../core/models';
import { sexLabel, unnamedPersonName } from '../core/labels';
import { SearchResubmit } from './search-box';

type SearchState =
  | { status: 'idle' }
  | { status: 'loading' }
  | { status: 'failed'; message: string }
  | { status: 'ready'; result: SearchResult };

@Component({
  imports: [RouterLink, HlmAlert, HlmCardImports],
  template: `
    <h1 class="mb-4 text-2xl font-semibold">Search</h1>
    @let current = state();
    @switch (current.status) {
      @case ('failed') {
        <div hlmAlert variant="destructive">{{ current.message }}</div>
      }
      @case ('ready') {
        @if (current.result.results.length === 0) {
          <p class="text-muted-foreground">No persons match.</p>
        } @else {
          <section hlmCard>
            <div hlmCardContent>
              <ul class="divide-y divide-border">
                @for (hit of current.result.results; track hit.id) {
                  <li class="py-1.5">
                    <a class="font-medium hover:underline" [routerLink]="['/persons', hit.id]">{{ hit.untrusted.nameAsWritten ?? unnamedPersonName }}</a>
                    @if (hit.untrusted.writtenAs) {
                      <span class="written-as">, written <i>"{{ hit.untrusted.writtenAs }}"</i> in {{ hit.untrusted.writtenInSourceTitle }}</span>
                    }
                    {{ ' ' }}<span class="text-muted-foreground">{{ sexLabel(hit.sex) }}</span>
                  </li>
                }
              </ul>
            </div>
          </section>
        }
        @if (current.result.truncated) {
          <p class="text-muted-foreground">More matches than shown. Narrow the search.</p>
        }
      }
    }
  `,
})
export class SearchPage {
  protected readonly sexLabel = sexLabel;
  protected readonly unnamedPersonName = unnamedPersonName;
  private readonly api = inject(ApiService);
  private readonly resubmit = inject(SearchResubmit);
  private readonly route = inject(ActivatedRoute);


  protected readonly state = loadOn<ParamMap, SearchState>(
    this.resubmit.requests.pipe(
      startWith(undefined),
      switchMap(() => this.route.queryParamMap),
    ),
    (query) => {
      const q = query.get('q');
      return q === null
        ? of<SearchState>({ status: 'idle' })
        : this.api.search(q).pipe(map((result): SearchState => ({ status: 'ready', result })));
    },
    (error) => {
      const refusal = error instanceof HttpErrorResponse && error.status === 400 ? serverMessage(error) : null;
      return { status: 'failed', message: refusal ?? 'The search failed. Try again.' };
    },
    { status: 'loading' },
  );
}
