import { Component, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { forkJoin, map, of } from 'rxjs';
import { HlmAlert } from '@spartan-ng/helm/alert';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmCardImports } from '@spartan-ng/helm/card';
import { ApiService } from '../core/api.service';
import { SessionService } from '../core/session.service';
import { NewRecords } from '../edit/new-records';
import { Site } from '../core/site';
import { loadOn } from '../core/route-load';
import { CitationListResult, SearchResult } from '../core/models';
import { CitationListItem } from '../citations/citation-list-item';
import { PersonListItem } from '../persons/person-list-item';

/** How many citations and persons the start page lists. */
const recentCount = 10;

type StartState =
  | { status: 'loading' }
  | { status: 'failed' }
  | { status: 'ready'; persons: SearchResult; citations: CitationListResult };

/** The start page: the citations and persons added last, so there is always a way back to them. */
@Component({
  imports: [RouterLink, HlmAlert, HlmButton, HlmCardImports, CitationListItem, PersonListItem],
  template: `
    @let current = state();
    @switch (current.status) {
      @case ('failed') {
        <h1 class="mb-4 text-2xl font-semibold">{{ site.name() }}</h1>
        <div hlmAlert variant="destructive" role="alert">
          Could not load what was added last. Try again.
        </div>
      }
      @case ('ready') {
        <h1 class="mb-4 text-2xl font-semibold">{{ site.name() }}</h1>
        @if (current.persons.results.length === 0 && current.citations.results.length === 0) {
          <section hlmCard class="start-here">
            <header hlmCardHeader>
              <h2 hlmCardTitle>Nothing here yet</h2>
              @if (session.canEdit()) {
                <p hlmCardDescription>
                  Start with a citation, such as a baptism or a marriage in a register, and add the
                  people it names. Or add a person on their own.
                </p>
              } @else {
                <p hlmCardDescription>Nothing has been added to the tree yet.</p>
              }
            </header>
            @if (session.canEdit()) {
              <div hlmCardContent class="flex flex-wrap gap-2">
                <a hlmBtn routerLink="/citations/new">New citation</a>
                <button hlmBtn type="button" variant="outline" (click)="newRecords.create('persons')">New person</button>
              </div>
            }
          </section>
        } @else {
          <div class="grid items-start gap-4 lg:grid-cols-2">
            <section hlmCard class="persons">
              <header hlmCardHeader class="flex items-center justify-between gap-2">
                <h2 hlmCardTitle>Recent people</h2>
                @if (session.canEdit()) {
                  <button hlmBtn type="button" variant="outline" size="sm" (click)="newRecords.create('persons')">New person</button>
                }
              </header>
              <div hlmCardContent>
                @if (current.persons.results.length === 0) {
                  <p class="text-muted-foreground">No people yet.</p>
                } @else {
                  <ul class="divide-y divide-border">
                    @for (hit of current.persons.results; track hit.id) {
                      <li [appPersonListItem]="hit"></li>
                    }
                  </ul>
                }
              </div>
            </section>

            <section hlmCard class="citations">
              <header hlmCardHeader class="flex items-center justify-between gap-2">
                <h2 hlmCardTitle>Recent citations</h2>
                @if (session.canEdit()) {
                  <a hlmBtn variant="outline" size="sm" routerLink="/citations/new">New citation</a>
                }
              </header>
              <div hlmCardContent>
                @if (current.citations.results.length === 0) {
                  <p class="text-muted-foreground">No citations yet.</p>
                } @else {
                  <ul class="divide-y divide-border">
                    @for (citation of current.citations.results; track citation.citationId) {
                      <li [appCitationListItem]="citation"></li>
                    }
                  </ul>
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
  protected readonly session = inject(SessionService);
  protected readonly site = inject(Site);
  protected readonly newRecords = inject(NewRecords);
  private readonly api = inject(ApiService);

  protected readonly state = loadOn<null, StartState>(
    of(null),
    () =>
      forkJoin({
        persons: this.api.recentPersons(recentCount),
        citations: this.api.citations(null, recentCount),
      }).pipe(map((found): StartState => ({ status: 'ready', ...found }))),
    () => ({ status: 'failed' }),
    { status: 'loading' },
  );
}
