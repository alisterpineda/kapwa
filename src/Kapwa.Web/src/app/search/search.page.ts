import { Component, inject } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { ActivatedRoute, ParamMap, RouterLink } from '@angular/router';
import { forkJoin, map, startWith, switchMap } from 'rxjs';
import { HlmAlert } from '@spartan-ng/helm/alert';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmCardImports } from '@spartan-ng/helm/card';
import { ApiService } from '../core/api.service';
import { loadOn } from '../core/route-load';
import { serverMessage } from '../core/server-message';
import { CitationListResult, SearchResult } from '../core/models';
import { CitationListItem } from '../citations/citation-list-item';
import { PersonListItem } from '../persons/person-list-item';
import { SearchResubmit } from './search-box';

/** How many citations and persons the start page lists, and how many of each a search shows. */
const recentCount = 10;
const searchCount = 20;

type SearchState =
  | { status: 'loading' }
  | { status: 'failed'; message: string }
  /** `query` is the text searched for, or null on the start page, which lists what was added last. */
  | { status: 'ready'; query: string | null; persons: SearchResult; citations: CitationListResult };

/**
 * The start page. With no search it lists the citations and persons added last, so there is always a way back to them.
 * With a search it lists the persons whose name matches and the citations whose source title or names match.
 */
@Component({
  imports: [RouterLink, HlmAlert, HlmButton, HlmCardImports, CitationListItem, PersonListItem],
  template: `
    @let current = state();
    @switch (current.status) {
      @case ('failed') {
        <h1 class="mb-4 text-2xl font-semibold">Search</h1>
        <div hlmAlert variant="destructive" role="alert">{{ current.message }}</div>
      }
      @case ('ready') {
        @let searching = current.query !== null;
        <h1 class="mb-4 text-2xl font-semibold">
          @if (searching) {
            Results for "{{ current.query }}"
          } @else {
            Kapwa
          }
        </h1>
        @if (!searching && current.persons.results.length === 0 && current.citations.results.length === 0) {
          <section hlmCard class="start-here">
            <header hlmCardHeader>
              <h2 hlmCardTitle>Nothing here yet</h2>
              <p hlmCardDescription>
                Start with a citation, such as a baptism or a marriage in a register, and add the people it names. Or add a person on their own.
              </p>
            </header>
            <div hlmCardContent class="flex flex-wrap gap-2">
              <a hlmBtn routerLink="/citations/new">New citation</a>
              <a hlmBtn variant="outline" routerLink="/persons/new">New person</a>
            </div>
          </section>
        } @else {
          <div class="grid items-start gap-4 lg:grid-cols-2">
            <section hlmCard class="persons">
              <header hlmCardHeader class="flex items-center justify-between gap-2">
                <h2 hlmCardTitle>{{ searching ? 'Persons' : 'Recent persons' }}</h2>
                @if (!searching) {
                  <a hlmBtn variant="outline" size="sm" routerLink="/persons/new">New person</a>
                }
              </header>
              <div hlmCardContent>
                @if (current.persons.results.length === 0) {
                  <p class="text-muted-foreground">{{ searching ? 'No persons match.' : 'No persons yet.' }}</p>
                } @else {
                  <ul class="divide-y divide-border">
                    @for (hit of current.persons.results; track hit.id) {
                      <li [appPersonListItem]="hit"></li>
                    }
                  </ul>
                }
                @if (searching && current.persons.truncated) {
                  <p class="text-muted-foreground mt-2 text-sm">More matches than shown. Narrow the search.</p>
                }
              </div>
            </section>

            <section hlmCard class="citations">
              <header hlmCardHeader class="flex items-center justify-between gap-2">
                <h2 hlmCardTitle>{{ searching ? 'Citations' : 'Recent citations' }}</h2>
                @if (!searching) {
                  <a hlmBtn variant="outline" size="sm" routerLink="/citations/new">New citation</a>
                }
              </header>
              <div hlmCardContent>
                @if (current.citations.results.length === 0) {
                  <p class="text-muted-foreground">{{ searching ? 'No citations match.' : 'No citations yet.' }}</p>
                } @else {
                  <ul class="divide-y divide-border">
                    @for (citation of current.citations.results; track citation.citationId) {
                      <li [appCitationListItem]="citation"></li>
                    }
                  </ul>
                }
                @if (searching && current.citations.truncated) {
                  <p class="text-muted-foreground mt-2 text-sm">More citations than shown. Narrow the search.</p>
                }
              </div>
            </section>
          </div>
        }
      }
    }
  `,
})
export class SearchPage {
  private readonly api = inject(ApiService);
  private readonly resubmit = inject(SearchResubmit);
  private readonly route = inject(ActivatedRoute);

  protected readonly state = loadOn<ParamMap, SearchState>(
    this.resubmit.requests.pipe(
      startWith(undefined),
      switchMap(() => this.route.queryParamMap),
    ),
    (params) => {
      const query = params.get('q');
      return forkJoin({
        persons: query === null ? this.api.recentPersons(recentCount) : this.api.search(query),
        citations: this.api.citations(query, query === null ? recentCount : searchCount),
      }).pipe(map((found): SearchState => ({ status: 'ready', query, ...found })));
    },
    (error) => {
      const refusal = error instanceof HttpErrorResponse && error.status === 400 ? serverMessage(error) : null;
      return { status: 'failed', message: refusal ?? 'The search failed. Try again.' };
    },
    { status: 'loading' },
  );
}
