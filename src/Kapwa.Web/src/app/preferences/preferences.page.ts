import { Component, computed, inject, linkedSignal, signal } from '@angular/core';
import { ActivatedRoute } from '@angular/router';
import { HlmAlert } from '@spartan-ng/helm/alert';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmCardImports } from '@spartan-ng/helm/card';
import { ApiService } from '../core/api.service';
import { readBrowserSelf, writeBrowserSelf } from '../core/browser-self';
import { EditService, writeMessage } from '../core/edit.service';
import { ListFailed } from '../core/list-failed';
import { LifeDatesView, RelatedPersonView, SearchHit, SelfSuggestionView } from '../core/models';
import { loadOnOpen, readyValue } from '../core/route-load';
import { SaveFooter } from '../core/save-footer';
import { SessionService } from '../core/session.service';
import { HasUnsavedChanges } from '../core/unsaved-changes.guard';
import { unnamedPersonName } from '../core/labels';
import { PersonPicker } from '../edit/person-picker';
import { lifeYears, relatedName } from '../persons/person-lines';
import { LinkedPerson } from './linked-person';
import { SelfSuggestion, suggestionTitle } from './self-suggestion';

/** The person entered as the user, whether the server gave them or a search did. */
interface Self {
  id: string;
  name: string;
  life: LifeDatesView | null;
}

function selfOf(person: RelatedPersonView | null | undefined): Self | null {
  return person ? { id: person.personId, name: relatedName(person), life: person.life ?? null } : null;
}

/** The signed-in reader's own preferences, one card for each area: for now who they are in the tree alone. */
@Component({
  imports: [HlmAlert, HlmButton, HlmCardImports, LinkedPerson, ListFailed, PersonPicker, SaveFooter, SelfSuggestion],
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
          <form hlmCard aria-labelledby="self-heading" (submit)="$event.preventDefault(); save()">
            <div hlmCardHeader>
              <h2 hlmCardTitle id="self-heading">Who you are</h2>
              <p hlmCardDescription>
                Each person's page then says how they are related to you.
                {{ keptInBrowser() ? 'This is kept in this browser only.' : 'Only you and the agents signed in as you are told.' }}
              </p>
            </div>

            <div hlmCardContent>
              @if (shown(); as self) {
                <div class="flex flex-wrap items-center justify-between gap-3">
                  <app-linked-person [personId]="self.id" [name]="self.name" [details]="years()" />
                  <div class="flex flex-wrap items-center gap-2">
                    <button hlmBtn type="button" variant="outline" size="sm" (click)="chooseAnother()">Choose someone else</button>
                    <button hlmBtn type="button" variant="outline" size="sm" (click)="clear()">Clear</button>
                  </div>
                </div>
              } @else {
                <div class="max-w-md space-y-4">
                  @if (offered(); as suggestion) {
                    <div class="space-y-2">
                      <h3 class="text-sm font-medium">{{ titleOf(suggestion) }}</h3>
                      <app-self-suggestion [suggestion]="suggestion" [expanded]="expanded()" (picked)="pick($event)" (showAll)="expanded.set(true)" />
                    </div>
                  }
                  <app-person-picker [label]="offered() ? 'Or find yourself' : 'Find yourself'" [describes]="false" (picked)="pick($event)" />
                </div>
              }
              @if (message(); as text) {
                <div hlmAlert variant="destructive" class="mt-4">{{ text }}</div>
              }
            </div>

            <div hlmCardFooter>
              <app-save-footer [dirty]="dirty()" [justSaved]="justSaved()" [discardable]="picking() && saved() !== null" (discarded)="discard()">
                <button hlmBtn type="submit" size="sm" [disabled]="!dirty()">Save</button>
              </app-save-footer>
            </div>
          </form>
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
  /** The person the server gave. */
  private readonly given = computed(() => selfOf(this.loaded()?.self.person));
  /** The person the server last saved or sent, not the choice since; null while nobody is chosen. */
  protected readonly saved = linkedSignal(() => this.given());
  /** The person entered, which Save sends; null for nobody. */
  private readonly entered = linkedSignal(() => this.given());
  /** Whether the user asked to choose someone else than the person entered, and has not picked one. */
  protected readonly picking = signal(false);
  /** The person the card names, or null while it shows the search instead. */
  protected readonly shown = computed(() => (this.picking() ? null : this.entered()));
  /**
   * Who the user may be, as offered above the search, or null when there is nobody to offer. The person saved is left
   * out while the user chooses someone else.
   */
  protected readonly offered = computed<SelfSuggestionView | null>(() => {
    const suggestion = this.loaded()?.self.suggestion;
    if (!suggestion) {
      return null;
    }
    const except = this.picking() ? this.saved()?.id : undefined;
    const people = suggestion.people.filter((hit) => hit.id !== except);
    // With more matches than were sent, the person left out may be one not sent, and the total is then one too high.
    const total = suggestion.total - (suggestion.people.length - people.length);
    return people.length > 0 ? { total, people } : null;
  });
  protected readonly titleOf = suggestionTitle;
  /** Whether many suggested people are listed: asked for on the page, or by its address. */
  protected readonly expanded = signal(inject(ActivatedRoute).snapshot.queryParamMap.get('show') === 'matches');
  /** The life years of the person named. */
  protected readonly years = computed(() => lifeYears(this.shown()?.life));
  protected readonly dirty = computed(() => this.entered()?.id !== this.saved()?.id);
  /** Why the last save was refused, or null. */
  protected readonly message = signal<string | null>(null);
  /** Shows a brief Saved indicator right after a save. */
  protected readonly justSaved = signal(false);
  /** Whether Discard was pressed and nothing entered since: a save still being sent then sets the person entered. */
  private discarded = false;

  /** Used by `unsavedChangesGuard` to warn before navigating away with unsaved edits. */
  hasUnsavedChanges(): boolean {
    return this.dirty();
  }

  protected onBeforeUnload(event: BeforeUnloadEvent): void {
    if (this.dirty()) {
      event.preventDefault();
    }
  }

  protected pick(hit: SearchHit): void {
    this.message.set(null);
    this.discarded = false;
    this.entered.set({ id: hit.id, name: hit.untrusted.nameAsWritten ?? unnamedPersonName, life: hit.life ?? null });
    this.picking.set(false);
  }

  /** Opens the search, dropping a pick not yet saved. */
  protected chooseAnother(): void {
    this.message.set(null);
    this.entered.set(this.saved());
    this.picking.set(true);
  }

  protected clear(): void {
    this.message.set(null);
    this.discarded = false;
    this.entered.set(null);
  }

  protected discard(): void {
    this.message.set(null);
    this.justSaved.set(false);
    this.picking.set(false);
    this.discarded = true;
    this.entered.set(this.saved());
  }

  protected save(): void {
    if (!this.dirty()) {
      return;
    }
    this.message.set(null);
    this.justSaved.set(false);
    this.discarded = false;
    const self = this.entered();
    if (this.keptInBrowser()) {
      if (writeBrowserSelf(self?.id ?? null)) {
        this.kept(self);
      } else {
        this.message.set('This browser did not keep your choice. Check that it lets this site store data.');
      }
      return;
    }
    this.edit.setSelf(self?.id ?? null).subscribe({
      next: () => this.kept(self),
      error: (error: unknown) => this.message.set(writeMessage(error)),
    });
  }

  /** Shows `self` as saved and tells the session. */
  private kept(self: Self | null): void {
    this.saved.set(self);
    // What the user changed while the save was sent stays. An open search and Discard have nothing entered but the
    // person saved.
    if (this.picking() || this.discarded) {
      this.entered.set(self);
    }
    this.session.user.update((user) => user && { ...user, personId: self?.id ?? null });
    this.justSaved.set(true);
  }
}
