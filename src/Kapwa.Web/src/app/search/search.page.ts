import { Component, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { forkJoin } from 'rxjs';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmCardImports } from '@spartan-ng/helm/card';
import { provideIcons } from '@ng-icons/core';
import { lucideBookOpen } from '@ng-icons/lucide';
import { ApiService } from '../core/api.service';
import { SessionService } from '../core/session.service';
import { NewRecords } from '../edit/new-records';
import { PageNotice } from '../core/page-notice';
import { Site } from '../core/site';
import { loadOnOpen } from '../core/route-load';
import { ListFailed } from '../core/list-failed';
import { CitationListItem } from '../citations/citation-list-item';
import { PersonListItem } from '../persons/person-list-item';
import { SelfCard } from './self-card';

/** How many citations and persons the start page lists. */
const recentCount = 10;

/** The start page: the citations and persons added last, so there is always a way back to them. */
@Component({
  imports: [RouterLink, ListFailed, HlmButton, HlmCardImports, CitationListItem, PageNotice, PersonListItem, SelfCard],
  providers: [provideIcons({ lucideBookOpen })],
  template: `
    <h1 class="mb-4 text-2xl font-semibold">{{ site.name() }}</h1>
    <app-self-card />
    @let current = added.state();
    @switch (current.status) {
      @case ('failed') {
        <app-list-failed what="what was added last" (again)="added.reload()" />
      }
      @case ('ready') {
        @if (current.value.persons.results.length === 0 && current.value.citations.results.length === 0) {
          <app-page-notice
            class="start-here"
            icon="lucideBookOpen"
            heading="Nothing here yet"
            [text]="session.canEdit() ? 'Start with a citation, such as a baptism or a marriage in a register, and add the people it names. Or add a person on their own.' : 'Nothing has been added to the tree yet.'"
            [inPage]="true"
          >
            @if (session.canEdit()) {
              <div class="flex flex-wrap justify-center gap-2">
                <a hlmBtn routerLink="/citations/new">New citation</a>
                <button hlmBtn type="button" variant="outline" (click)="newRecords.create('persons')">New person</button>
              </div>
            }
          </app-page-notice>
        } @else {
          <div class="grid items-start gap-4 lg:grid-cols-2">
            <section hlmCard class="persons">
              <header hlmCardHeader>
                <h2 hlmCardTitle>Recent people</h2>
                @if (session.canEdit()) {
                  <div hlmCardAction>
                    <button hlmBtn type="button" variant="outline" size="sm" (click)="newRecords.create('persons')">New person</button>
                  </div>
                }
              </header>
              <div hlmCardContent>
                @if (current.value.persons.results.length === 0) {
                  <p class="text-muted-foreground">No people yet.</p>
                } @else {
                  <ul class="divide-y divide-border">
                    @for (hit of current.value.persons.results; track hit.id) {
                      <li [appPersonListItem]="hit"></li>
                    }
                  </ul>
                }
              </div>
            </section>

            <section hlmCard class="citations">
              <header hlmCardHeader>
                <h2 hlmCardTitle>Recent citations</h2>
                @if (session.canEdit()) {
                  <div hlmCardAction>
                    <a hlmBtn variant="outline" size="sm" routerLink="/citations/new">New citation</a>
                  </div>
                }
              </header>
              <div hlmCardContent>
                @if (current.value.citations.results.length === 0) {
                  <p class="text-muted-foreground">No citations yet.</p>
                } @else {
                  <ul class="divide-y divide-border">
                    @for (citation of current.value.citations.results; track citation.citationId) {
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

  protected readonly added = loadOnOpen(() =>
    forkJoin({
      persons: this.api.recentPersons(recentCount),
      citations: this.api.citations(null, recentCount),
    }),
  );
}
