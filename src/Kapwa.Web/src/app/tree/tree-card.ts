import { Component, Injector, afterNextRender, computed, effect, inject, input, output } from '@angular/core';
import { toObservable } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideLocateFixed, lucideUserRound } from '@ng-icons/lucide';
import { BrnOverlayRef } from '@spartan-ng/brain/overlay';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmPopoverImports } from '@spartan-ng/helm/popover';
import { HlmSkeletonImports } from '@spartan-ng/helm/skeleton';
import { Subject, map, merge } from 'rxjs';
import { ApiService } from '../core/api.service';
import { PersonView, TreePersonView } from '../core/models';
import { Loaded, loadOn, readyValue } from '../core/route-load';
import { PersonAvatar } from '../persons/person-avatar';
import { relatedName } from '../persons/person-lines';
import { cardLifeLines, cardMilitaryService, cardOccupations, cardPossibleMatches, lifeLine } from './tree-lines';

/**
 * The card a click on a box opens: who the person is, with the way to their page and to centre the tree on them. Their
 * family is left to the tree around them and to their page. It shows at once what the box knows, and reads the person
 * for the rest.
 */
@Component({
  selector: 'app-tree-card',
  imports: [RouterLink, HlmButton, HlmPopoverImports, HlmSkeletonImports, NgIcon, PersonAvatar],
  providers: [provideIcons({ lucideLocateFixed, lucideUserRound })],
  host: { class: 'flex flex-col gap-3' },
  template: `
    <div class="flex items-center gap-3">
      <app-person-avatar [person]="person()" size="lg" />
      <div hlmPopoverHeader class="min-w-0">
        <h2 hlmPopoverTitle class="wrap-anywhere">{{ name() }}</h2>
        @for (line of life(); track line) {
          <p hlmPopoverDescription class="tree-card-life text-xs">{{ line }}</p>
        }
        @if (occupations(); as text) {
          <p hlmPopoverDescription class="tree-card-occupations line-clamp-2 text-xs">{{ text }}</p>
        }
        @if (militaryService(); as text) {
          <p hlmPopoverDescription class="tree-card-service line-clamp-2 text-xs">{{ text }}</p>
        }
        @if (possibleMatches(); as text) {
          <p hlmPopoverDescription class="tree-card-match text-xs">{{ text }}</p>
        }
        @if (state().status === 'loading') {
          <div class="tree-card-loading py-0.5" role="status" aria-label="Loading"><hlm-skeleton class="h-3 w-32" /></div>
        }
      </div>
    </div>
    @if (state().status === 'failed') {
      <p class="text-xs text-muted-foreground" role="alert">
        Could not load their details.
        <button type="button" hlmBtn variant="link" class="h-auto p-0 text-xs" (click)="again.next()">Try again</button>
      </p>
    }
    <div class="flex flex-wrap gap-2">
      <a hlmBtn size="sm" class="max-md:h-10" [routerLink]="['/persons', person().personId]">
        <ng-icon name="lucideUserRound" aria-hidden="true" />
        Person page
      </a>
      @if (!root()) {
        <button type="button" hlmBtn size="sm" variant="outline" class="max-md:h-10" (click)="centre.emit(person().personId)">
          <ng-icon name="lucideLocateFixed" aria-hidden="true" />
          Centre tree here
        </button>
      }
    </div>
  `,
})
export class TreeCard {
  readonly person = input.required<TreePersonView>();
  /** Whether the tree is centred on this person already. */
  readonly root = input(false);
  /** Asks for the tree to be centred on the person, by their ID. */
  readonly centre = output<string>();

  private readonly api = inject(ApiService);
  protected readonly again = new Subject<void>();
  private readonly personId = computed(() => this.person().personId);
  protected readonly state = loadOn<string, Loaded<PersonView>>(
    merge(toObservable(this.personId), this.again.pipe(map(() => this.personId()))),
    (id) => this.api.person(id).pipe(map((value): Loaded<PersonView> => ({ status: 'ready', value }))),
    () => ({ status: 'failed' }),
    { status: 'loading' },
  );
  private readonly details = readyValue(this.state);

  protected readonly name = computed(() => relatedName(this.person()));
  /** The life in full once the person is read, until then the box's line. */
  protected readonly life = computed(() => {
    const details = this.details();
    const line = lifeLine(this.person());
    return details ? cardLifeLines(details) : line ? [line] : [];
  });
  protected readonly occupations = computed(() => {
    const details = this.details();
    return details ? cardOccupations(details) : null;
  });
  protected readonly militaryService = computed(() => {
    const details = this.details();
    return details ? cardMilitaryService(details) : null;
  });
  protected readonly possibleMatches = computed(() => {
    const details = this.details();
    return details ? cardPossibleMatches(details) : null;
  });

  constructor() {
    // The card grows as the details come in, so it is placed again to stay in the window.
    const overlay = inject(BrnOverlayRef);
    const injector = inject(Injector);
    effect(() => {
      if (this.state().status !== 'loading') {
        afterNextRender(() => overlay.updatePosition(), { injector });
      }
    });
  }
}
