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
import { EntryListItem, EntryListResult, SearchResult } from '../core/models';
import { sexLabel, unnamedPersonName } from '../core/labels';
import { locatorParts } from '../core/locator';
import { SearchResubmit } from './search-box';

/** How many entries and persons the start page lists, and how many of each a search shows. */
const recentCount = 10;
const searchCount = 20;

type SearchState =
  | { status: 'loading' }
  | { status: 'failed'; message: string }
  /** `query` is the text searched for, or null on the start page, which lists what was added last. */
  | { status: 'ready'; query: string | null; persons: SearchResult; entries: EntryListResult };

/** Where an entry is in its source, on one line: "folio 88 (recto) · entry 45 · image 212". */
export function entryLocator(entry: EntryListItem): string {
  return locatorParts({ ...entry.untrusted, folioSide: entry.folioSide })
    .map((part) => `${part.label.toLowerCase()} ${part.value}`)
    .join(' · ');
}

/**
 * The start page. With no search it lists the entries and persons added last, so there is always a way back to them.
 * With a search it lists the persons whose name matches and the entries whose source title or names match.
 */
@Component({
  imports: [RouterLink, HlmAlert, HlmButton, HlmCardImports],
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
        @if (!searching && current.persons.results.length === 0 && current.entries.results.length === 0) {
          <section hlmCard class="start-here">
            <header hlmCardHeader>
              <h2 hlmCardTitle>Nothing here yet</h2>
              <p hlmCardDescription>
                Start with a record entry, such as a baptism or a marriage, and add the people it names. Or add a person on their own.
              </p>
            </header>
            <div hlmCardContent class="flex flex-wrap gap-2">
              <a hlmBtn routerLink="/citations/new">New entry</a>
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
                      <li class="py-1.5">
                        <a class="font-medium hover:underline" [routerLink]="['/persons', hit.id]">{{ hit.untrusted.nameAsWritten ?? unnamedPersonName }}</a>
                        @if (hit.untrusted.writtenAs) {
                          <span class="written-as">, written <i>"{{ hit.untrusted.writtenAs }}"</i> in {{ hit.untrusted.writtenInSourceTitle }}</span>
                        }
                        {{ ' ' }}<span class="text-muted-foreground">{{ sexLabel(hit.sex) }}</span>
                      </li>
                    }
                  </ul>
                }
                @if (searching && current.persons.truncated) {
                  <p class="text-muted-foreground mt-2 text-sm">More matches than shown. Narrow the search.</p>
                }
              </div>
            </section>

            <section hlmCard class="entries">
              <header hlmCardHeader class="flex items-center justify-between gap-2">
                <h2 hlmCardTitle>{{ searching ? 'Entries' : 'Recent entries' }}</h2>
                @if (!searching) {
                  <a hlmBtn variant="outline" size="sm" routerLink="/citations/new">New entry</a>
                }
              </header>
              <div hlmCardContent>
                @if (current.entries.results.length === 0) {
                  <p class="text-muted-foreground">{{ searching ? 'No entries match.' : 'No entries yet.' }}</p>
                } @else {
                  <ul class="divide-y divide-border">
                    @for (entry of current.entries.results; track entry.citationId) {
                      <li class="py-1.5">
                        <a class="font-medium hover:underline" [routerLink]="['/citations', entry.citationId]">{{ entry.untrusted.sourceTitle }}</a>
                        @if (entryLocator(entry); as where) {
                          <div class="locator text-muted-foreground text-sm">{{ where }}</div>
                        }
                        @if (entry.untrusted.names.length > 0) {
                          <div class="names text-sm">{{ entry.untrusted.names.join(', ') }}</div>
                        }
                      </li>
                    }
                  </ul>
                }
                @if (searching && current.entries.truncated) {
                  <p class="text-muted-foreground mt-2 text-sm">More entries than shown. Narrow the search.</p>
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
  protected readonly sexLabel = sexLabel;
  protected readonly unnamedPersonName = unnamedPersonName;
  protected readonly entryLocator = entryLocator;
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
        entries: this.api.entries(query, query === null ? recentCount : searchCount),
      }).pipe(map((found): SearchState => ({ status: 'ready', query, ...found })));
    },
    (error) => {
      const refusal = error instanceof HttpErrorResponse && error.status === 400 ? serverMessage(error) : null;
      return { status: 'failed', message: refusal ?? 'The search failed. Try again.' };
    },
    { status: 'loading' },
  );
}
