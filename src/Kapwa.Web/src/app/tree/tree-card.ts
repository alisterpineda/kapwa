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
import { relatedName } from '../persons/person-lines';
import { TreeAvatar } from './tree-avatar';
import { cardFamily, cardLifeLines, cardOccupations, lifeLine } from './tree-lines';

/**
 * The card a click on a box opens: who the person is and their closest family, with the way to their page and to
 * centre the tree on them or, by a name, on a relative. It shows at once what the box knows, and reads the person for
 * the rest.
 */
@Component({
  selector: 'app-tree-card',
  imports: [RouterLink, HlmButton, HlmPopoverImports, HlmSkeletonImports, NgIcon, TreeAvatar],
  providers: [provideIcons({ lucideLocateFixed, lucideUserRound })],
  host: { class: 'flex flex-col gap-3' },
  template: `
    <div class="flex items-center gap-3">
      <app-tree-avatar [person]="person()" size="lg" />
      <div hlmPopoverHeader class="min-w-0">
        <h2 hlmPopoverTitle class="wrap-anywhere">{{ name() }}</h2>
        @for (line of life(); track line) {
          <p hlmPopoverDescription class="tree-card-life text-xs">{{ line }}</p>
        }
        @if (occupations(); as text) {
          <p hlmPopoverDescription class="tree-card-occupations line-clamp-2 text-xs">{{ text }}</p>
        }
      </div>
    </div>
    @switch (state().status) {
      @case ('loading') {
        <div class="tree-card-loading flex flex-col gap-2" role="status" aria-label="Loading">
          <hlm-skeleton class="h-4 w-4/5" />
          <hlm-skeleton class="h-4 w-3/5" />
        </div>
      }
      @case ('ready') {
        @if (family().length > 0) {
          <dl class="tree-card-family grid grid-cols-[auto_minmax(0,1fr)] gap-x-3 gap-y-2 text-xs">
            @for (row of family(); track row.label) {
              <dt class="text-muted-foreground">{{ row.label }}</dt>
              <dd class="flex flex-col gap-1">
                @for (relative of row.relatives; track relative.person.personId) {
                  <span>
                    <button
                      type="button"
                      hlmBtn
                      variant="link"
                      class="inline h-auto p-0 text-left text-xs whitespace-normal wrap-anywhere text-foreground inline-link"
                      [attr.aria-label]="'Centre tree on ' + relatedName(relative.person)"
                      (click)="centre.emit(relative.person.personId)"
                    >{{ relatedName(relative.person) }}</button>
                    @if (relative.meta; as meta) {
                      <span class="text-muted-foreground">{{ ' · ' + meta }}</span>
                    }
                  </span>
                }
                @if (row.more > 0) {
                  <span class="text-muted-foreground">and {{ row.more }} more</span>
                }
              </dd>
            }
          </dl>
        }
      }
      @default {
        <p class="text-xs text-muted-foreground" role="alert">
          Could not load their details.
          <button type="button" hlmBtn variant="link" class="h-auto p-0 text-xs" (click)="again.next()">Try again</button>
        </p>
      }
    }
    <div class="flex flex-wrap gap-2">
      <a hlmBtn size="sm" [routerLink]="['/persons', person().personId]">
        <ng-icon name="lucideUserRound" aria-hidden="true" />
        Person page
      </a>
      @if (!root()) {
        <button type="button" hlmBtn size="sm" variant="outline" (click)="centre.emit(person().personId)">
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
  /** Asks for the tree to be centred on the person with this ID, the card's own or a relative. */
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

  protected readonly relatedName = relatedName;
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
  protected readonly family = computed(() => {
    const details = this.details();
    return details ? cardFamily(details) : [];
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
