import { Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Router, RouterLink } from '@angular/router';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideX } from '@ng-icons/lucide';
import { HlmAlertImports } from '@spartan-ng/helm/alert';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmCardImports } from '@spartan-ng/helm/card';
import { ApiService } from '../core/api.service';
import { EditService, writeMessage } from '../core/edit.service';
import { SearchHit, SelfSuggestionView } from '../core/models';
import { SessionService } from '../core/session.service';
import { Toasts } from '../core/toasts';
import { relatedName } from '../persons/person-lines';
import { SelfSuggestion, suggestionTitle } from '../preferences/self-suggestion';

/**
 * The start page's question of who the user is, asked of someone who has never chosen anyone or closed it. After a
 * choice it confirms it until the page is left. It draws nothing when there is nothing to ask.
 */
@Component({
  selector: 'app-self-card',
  imports: [HlmAlertImports, HlmButton, HlmCardImports, NgIcon, RouterLink, SelfSuggestion],
  providers: [provideIcons({ lucideX })],
  host: { class: 'block' },
  template: `
    @if (shown(); as suggestion) {
      <section hlmCard class="mb-4" aria-labelledby="self-card-heading">
        <header hlmCardHeader>
          @if (chosen(); as person) {
            <h2 hlmCardTitle id="self-card-heading">You're {{ nameOf(person) }}</h2>
            <p hlmCardDescription>Each person's page now says how they're related to you.</p>
          } @else {
            <h2 hlmCardTitle id="self-card-heading">{{ titleOf(suggestion) }}</h2>
            <p hlmCardDescription>See how you're related to everyone in the tree.</p>
          }
          <div hlmCardAction>
            <button hlmBtn type="button" variant="ghost" size="icon-sm" aria-label="Close" (click)="close()">
              <ng-icon name="lucideX" />
            </button>
          </div>
        </header>
        <div hlmCardContent>
          @if (chosen(); as person) {
            <div class="flex flex-wrap gap-2">
              <a hlmBtn size="sm" [routerLink]="['/persons', person.id]">Open your page</a>
              <a hlmBtn variant="outline" size="sm" routerLink="/preferences">Change</a>
            </div>
          } @else {
            <app-self-suggestion class="max-w-md" [suggestion]="suggestion" (picked)="pick($event)" (showAll)="showAll()" />
          }
          @if (message(); as text) {
            <div hlmAlert variant="destructive" class="mt-4"><p hlmAlertDescription>{{ text }}</p></div>
          }
        </div>
      </section>
    }
  `,
})
export class SelfCard {
  private readonly api = inject(ApiService);
  private readonly edit = inject(EditService);
  private readonly session = inject(SessionService);
  private readonly toasts = inject(Toasts);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);

  /** Who the user may be, once the server has said to ask them. */
  private readonly asked = signal<SelfSuggestionView | null>(null);
  private readonly closed = signal(false);
  /** Who the card asks about, or null while it is not drawn. */
  protected readonly shown = computed(() => (this.closed() ? null : this.asked()));
  /** The person the user has said here that they are, once saved. */
  protected readonly chosen = signal<SearchHit | null>(null);
  /** Why the last choice was refused, or null. One that comes once the card is gone shows as a toast instead. */
  protected readonly message = signal<string | null>(null);
  /** Whether a choice is being sent. */
  private saving = false;

  protected readonly titleOf = suggestionTitle;
  protected readonly nameOf = relatedName;

  constructor() {
    // A shared password's session has no user, and someone who has chosen a person has answered.
    const user = this.session.user();
    if (user?.userId && !user.personId) {
      this.api
        .preferences()
        .pipe(takeUntilDestroyed())
        .subscribe({
          next: ({ self }) => this.asked.set(self.asksOnHome ? (self.suggestion ?? null) : null),
          // The page is complete without the card, so a failed load says nothing.
          error: () => undefined,
        });
    }
  }

  protected pick(hit: SearchHit): void {
    if (this.saving) {
      return;
    }
    this.saving = true;
    this.message.set(null);
    this.edit.setSelf(hit.id).subscribe({
      next: () => {
        this.saving = false;
        this.chosen.set(hit);
        this.session.setPerson(hit.id);
      },
      error: (error: unknown) => {
        this.saving = false;
        // The card is gone once it is closed or the page is left, and its message with it.
        if (this.closed() || this.destroyRef.destroyed) {
          this.toasts.error('Could not save who you are', writeMessage(error));
        } else {
          this.message.set(writeMessage(error));
        }
      },
    });
  }

  protected showAll(): void {
    void this.router.navigate(['/preferences'], { queryParams: { show: 'matches' } });
  }

  /** Hides the card. A choice has already ended it for good, so only closing it unanswered is sent. */
  protected close(): void {
    this.closed.set(true);
    if (!this.chosen()) {
      this.edit.closeHomeCard().subscribe({ error: () => this.toasts.error('Could not close this for good') });
    }
  }
}
