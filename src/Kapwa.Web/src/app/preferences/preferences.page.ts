import { Component, computed, inject, signal, viewChild } from '@angular/core';
import { ActivatedRoute } from '@angular/router';
import { Observable, tap } from 'rxjs';
import { ApiService } from '../core/api.service';
import { readBrowserSelf, writeBrowserSelf } from '../core/browser-self';
import { EditService, writeMessage } from '../core/edit.service';
import { ListFailed } from '../core/list-failed';
import { SelfSuggestionView } from '../core/models';
import { loadOnOpen, readyValue } from '../core/route-load';
import { SessionService } from '../core/session.service';
import { HasUnsavedChanges } from '../core/unsaved-changes.guard';
import { PersonChoiceCard } from './person-choice-card';
import { SelfSuggestion, suggestionTitle } from './self-suggestion';

/** The signed-in reader's own preferences, one card for each area: for now who they are in the tree alone. */
@Component({
  imports: [ListFailed, PersonChoiceCard, SelfSuggestion],
  host: {
    '(window:beforeunload)': 'onBeforeUnload($event)',
  },
  template: `
    <div class="max-w-4xl space-y-6 pb-8">
      <h1 class="text-2xl font-semibold tracking-tight">Preferences</h1>

      @if (state(); as current) {
        @if (current.status === 'failed') {
          <app-list-failed what="your preferences" (again)="preferences.reload()" />
        } @else if (current.status === 'ready') {
          <app-person-choice-card #card heading="Who you are" [searchLabel]="offered(card) ? 'Or find yourself' : 'Find yourself'" [given]="current.value.self.person" [save]="save" [refusal]="refusal">
            Each person's page then says how they are related to you.
            {{ keptInBrowser() ? 'This is kept in this browser only.' : 'Only you, the admins and the agents signed in as you are told, and an admin can change it.' }}
            @if (offered(card); as suggestion) {
              <div suggested class="space-y-2">
                <h3 class="text-sm font-medium">{{ titleOf(suggestion) }}</h3>
                <app-self-suggestion [suggestion]="suggestion" [expanded]="expanded()" (picked)="card.pick($event)" (showAll)="expanded.set(true)" />
              </div>
            }
          </app-person-choice-card>
        }
      }
    </div>
  `,
})
export class PreferencesPage implements HasUnsavedChanges {
  private readonly api = inject(ApiService);
  private readonly edit = inject(EditService);
  private readonly session = inject(SessionService);

  /** Whether the choice is kept in this browser, as a shared password's session has no user to keep it for. */
  protected readonly keptInBrowser = computed(() => this.session.user()?.sharedPassword === true);
  protected readonly preferences = loadOnOpen(() => this.api.preferences(readBrowserSelf() ?? undefined));
  protected readonly state = this.preferences.state;
  private readonly loaded = readyValue(this.state);
  private readonly choice = viewChild(PersonChoiceCard);
  protected readonly titleOf = suggestionTitle;
  /** Whether many suggested people are listed: asked for on the page, or by its address. */
  protected readonly expanded = signal(inject(ActivatedRoute).snapshot.queryParamMap.get('show') === 'matches');

  /** Used by `unsavedChangesGuard` to warn before navigating away with unsaved edits. */
  hasUnsavedChanges(): boolean {
    return this.choice()?.dirty() ?? false;
  }

  protected onBeforeUnload(event: BeforeUnloadEvent): void {
    if (this.hasUnsavedChanges()) {
      event.preventDefault();
    }
  }

  /**
   * Who the user may be, as offered above the card's search, or null when there is nobody to offer. The person saved is
   * left out while the user chooses someone else.
   */
  protected offered(card: PersonChoiceCard): SelfSuggestionView | null {
    const suggestion = this.loaded()?.self.suggestion;
    if (!suggestion) {
      return null;
    }
    const except = card.picking() ? card.saved()?.personId : undefined;
    const people = suggestion.people.filter((hit) => hit.id !== except);
    // With more matches than were sent, the person left out may be one not sent, and the total is then one too high.
    const total = suggestion.total - (suggestion.people.length - people.length);
    return people.length > 0 ? { total, people } : null;
  }

  /** Keeps who the user is, on their account or in this browser, and tells the session. */
  protected readonly save = (personId: string | null): Observable<void> =>
    (this.keptInBrowser()
      ? writeBrowserSelf(personId)
      : this.edit.setSelf(personId)
    ).pipe(tap(() => this.session.setPerson(personId)));

  protected readonly refusal = (error: unknown): string => writeMessage(error);
}
