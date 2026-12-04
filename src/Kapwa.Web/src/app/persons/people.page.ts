import { Component, DestroyRef, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmInput } from '@spartan-ng/helm/input';
import { HlmLabel } from '@spartan-ng/helm/label';
import { ApiService } from '../core/api.service';
import { SearchResult } from '../core/models';
import { RecentOrSearch } from '../core/recent-or-search';
import { PersonListItem } from './person-list-item';

/** How many persons the page lists before a search. */
export const peopleListed = 50;

/** Lists the persons added last, searches persons by name, and leads to the page that creates one. */
@Component({
  imports: [RouterLink, HlmButton, HlmInput, HlmLabel, PersonListItem],
  template: `
    <header class="mb-4 flex items-center justify-between gap-2">
      <h1 class="text-2xl font-semibold">People</h1>
      <a hlmBtn routerLink="/persons/new">New person</a>
    </header>
    <div class="grid gap-2">
      <label hlmLabel for="people-search">Search people by name</label>
      <div class="flex gap-2">
        <input #box hlmInput id="people-search" class="min-w-0 flex-1" type="search" (keydown.enter)="search(box.value)" />
        <button hlmBtn type="button" variant="outline" (click)="search(box.value)">Search</button>
      </div>
    </div>
    @if (failed()) {
      <p class="text-destructive mt-4 text-sm" role="alert">{{ query() === null ? 'Could not load the people. Try again.' : 'The search failed. Try again.' }}</p>
    } @else if (found(); as list) {
      @if (list.results.length === 0) {
        <p class="text-muted-foreground mt-4">{{ query() === null ? 'No people yet.' : 'No people match.' }}</p>
      } @else {
        @if (query() === null) {
          <h2 class="text-muted-foreground mt-6 text-sm font-medium">Added last</h2>
        }
        <ul class="people mt-2 divide-y divide-border">
          @for (hit of list.results; track hit.id) {
            <li [appPersonListItem]="hit"></li>
          }
        </ul>
        @if (list.truncated) {
          <p class="text-muted-foreground mt-2 text-sm">
            {{ query() === null ? 'There are more people than shown. Search to find the others.' : 'More matches than shown. Narrow the search.' }}
          </p>
        }
      }
    }
  `,
})
export class PeoplePage {
  private readonly api = inject(ApiService);
  private readonly list = new RecentOrSearch<SearchResult>((q) => (q === null ? this.api.recentPersons(peopleListed) : this.api.search(q)));

  protected readonly query = this.list.query;
  protected readonly found = this.list.found;
  protected readonly failed = this.list.failed;

  constructor() {
    inject(DestroyRef).onDestroy(() => this.list.cancel());
  }

  protected search(text: string): void {
    this.list.search(text);
  }
}
