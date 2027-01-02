import { Component, ElementRef, OnDestroy, afterRenderEffect, booleanAttribute, computed, inject, input, output, signal, untracked, viewChild } from '@angular/core';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideChevronDown, lucideUserRound, lucideX } from '@ng-icons/lucide';
import { BrnCommand } from '@spartan-ng/brain/command';
import { BrnDialogState } from '@spartan-ng/brain/dialog';
import { HlmAvatarImports } from '@spartan-ng/helm/avatar';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmCommandImports } from '@spartan-ng/helm/command';
import { HlmFieldImports } from '@spartan-ng/helm/field';
import { HlmPopoverImports } from '@spartan-ng/helm/popover';
import { HlmSkeletonImports } from '@spartan-ng/helm/skeleton';
import { ApiService } from '../core/api.service';
import { SearchHit, TreePersonView } from '../core/models';
import { PersonHit } from '../edit/person-hit';
import { PickerSearch } from '../edit/picker-search';
import { PersonAvatar } from './person-avatar';
import { lifeYears, relatedName } from './person-lines';

/** Who was chosen for a slot, with what the search said of them; null for the user, whom no search found. */
export interface PickedPerson {
  id: string;
  hit: SearchHit | null;
}

/** The tree answers the search, so the list shows every hit it gives rather than narrowing them again. */
const keepEvery = () => true;

/**
 * The place of one person, such as on a page that compares two or in a row of a table: a button that shows who they are,
 * or asks for someone, and opens a search of the tree to put another there. Before anything is typed the list offers the
 * user themselves, and, where the slot may be emptied, to clear it.
 */
@Component({
  selector: 'app-person-slot',
  imports: [HlmAvatarImports, HlmButton, HlmCommandImports, HlmFieldImports, HlmPopoverImports, HlmSkeletonImports, NgIcon, PersonAvatar, PersonHit],
  providers: [provideIcons({ lucideChevronDown, lucideUserRound, lucideX })],
  host: { class: 'block min-w-0' },
  template: `
    @if (loading()) {
      <hlm-skeleton class="h-14 w-full rounded-lg" />
    } @else {
      <hlm-popover align="start" sideOffset="4" [state]="state()" (stateChanged)="changed($event)">
        <button
          hlmBtn
          hlmPopoverTrigger
          type="button"
          variant="outline"
          class="slot w-full justify-start text-left font-normal"
          [class]="compact() ? '' : 'h-14 gap-2.5 px-3'"
          [size]="compact() ? 'sm' : 'default'"
          [attr.aria-label]="label() + ': ' + (name() ?? 'choose a person')"
        >
          @if (!compact()) {
            @if (person(); as person) {
              <app-person-avatar [person]="person" />
            } @else {
              <span hlmAvatar aria-hidden="true"><span hlmAvatarFallback><ng-icon name="lucideUserRound" /></span></span>
            }
          }
          <span class="min-w-0 flex-1" [class]="compact() ? 'flex items-baseline gap-1.5' : 'grid'">
            @if (name(); as name) {
              <span class="slot-name truncate font-medium">{{ name }}</span>
            } @else {
              <span class="truncate text-muted-foreground">Choose a person</span>
            }
            @if (years(); as years) {
              <span class="text-xs text-muted-foreground" [class]="compact() ? 'shrink-0' : 'truncate'">{{ years }}</span>
            }
          </span>
          <ng-icon name="lucideChevronDown" class="text-muted-foreground" aria-hidden="true" />
        </button>
        <hlm-popover-content class="min-w-72 p-0" [style.width.px]="width()" *hlmPopoverPortal="let ctx">
          <hlm-command [filter]="keepEvery" [search]="query()" (searchChange)="type($event)">
            <hlm-command-input placeholder="Search people by name" />
            <hlm-command-list aria-label="People in the tree">
              @if (offersSelf() || hits().length > 0) {
                <hlm-command-group>
                  @if (offersSelf()) {
                    <button hlmCommandItem class="you" value="you" (selected)="pick({ id: selfId()!, hit: null })">
                      <ng-icon name="lucideUserRound" aria-hidden="true" />
                      You
                    </button>
                  }
                  @for (hit of hits(); track hit.id) {
                    <button hlmCommandItem data-person-option [value]="hit.id" [disabled]="pending()" (selected)="pick({ id: hit.id, hit })">
                      <app-person-hit [hit]="hit" />
                    </button>
                  }
                </hlm-command-group>
              }
              @if (offersClear()) {
                <hlm-command-group>
                  <button hlmCommandItem value="clear" (selected)="clear()">
                    <ng-icon name="lucideX" aria-hidden="true" />
                    Clear
                  </button>
                </hlm-command-group>
              }
              @if (search.failed()) {
                <hlm-field-error forceShow class="block px-2 py-1.5">The search failed. Try again.</hlm-field-error>
              } @else if (typed().length < 2) {
                <div hlmCommandEmpty>Type at least two letters of a name.</div>
              } @else if (!pending() && hits().length === 0) {
                <div hlmCommandEmpty>No one else in the tree by that name.</div>
              } @else if (search.truncated()) {
                <p class="text-muted-foreground border-t px-2.5 py-2 text-xs">More matches than shown. Narrow the search.</p>
              }
            </hlm-command-list>
          </hlm-command>
        </hlm-popover-content>
      </hlm-popover>
    }
  `,
})
export class PersonSlot implements OnDestroy {
  /** Who is in the slot, or null for nobody. */
  readonly person = input.required<TreePersonView | null>();
  /** Whether someone is in the slot who is still being read. */
  readonly loading = input(false);
  /** What the slot is called. */
  readonly label = input.required<string>();
  /** The ID of a person who cannot be chosen: the one in the other slot. */
  readonly except = input<string | null>(null);
  /** The ID of the person in the tree the user has said they are, or null while they have not. */
  readonly selfId = input<string | null>(null);
  /** Whether the button is one small line with no photo, as for a row of a table. */
  readonly compact = input(false, { transform: booleanAttribute });
  /** Whether the list offers to take the person out of the slot. */
  readonly clearable = input(false, { transform: booleanAttribute });
  /** The person chosen to take the slot. */
  readonly picked = output<PickedPerson>();
  /** The person is to be taken out of the slot. */
  readonly cleared = output<void>();

  protected readonly keepEvery = keepEvery;
  protected readonly search = new PickerSearch(inject(ApiService), 'person');
  protected readonly state = signal<BrnDialogState>('closed');
  protected readonly query = signal('');
  private readonly element = inject<ElementRef<HTMLElement>>(ElementRef);
  /** The list's width: the button's, as it was when the list opened. */
  protected readonly width = signal(0);
  protected readonly typed = computed(() => this.query().trim());

  protected readonly name = computed(() => (this.person() ? relatedName(this.person()!) : null));
  protected readonly years = computed(() => lifeYears(this.person()?.life, { birth: 'born', death: 'died' }));

  /** The hits but the two people already in the slots. */
  protected readonly hits = computed(() => (this.search.hits() ?? []).filter((hit) => !this.taken(hit.id)));
  /** Whether a search is still to answer what is typed: until it does the hits are for earlier text, so none can be chosen. */
  protected readonly pending = computed(() => this.search.answered() !== this.typed());
  protected readonly offersSelf = computed(() => {
    const selfId = this.selfId();
    return this.typed() === '' && selfId !== null && !this.taken(selfId);
  });

  protected readonly offersClear = computed(() => this.clearable() && this.person() !== null && this.typed() === '');

  private readonly command = viewChild(BrnCommand);

  constructor() {
    // Spartan highlights the first row by itself when the list opens and when its text is emptied, and as the text changes
    // before the search has answered. The first of the people who can be chosen is highlighted once they are drawn, for
    // Enter to take, and nothing while there are none, so that Enter alone never takes Clear. Spartan does its part as or
    // before the list is drawn, so this runs in the read phase, which comes after, and again on every change of the text.
    // The key manager reads the highlighted row, so it is called untracked: otherwise moving to another row would run this
    // again and go back to the first.
    afterRenderEffect({
      read: () => {
        this.query();
        const ready = this.offersSelf() || (!this.pending() && this.hits().length > 0);
        const keys = this.command()?.keyManager;
        untracked(() => {
          if (ready) {
            keys?.setFirstItemActive();
          } else {
            keys?.setActiveItem(-1);
          }
        });
      },
    });
  }

  ngOnDestroy(): void {
    this.search.cancel();
  }

  /** Every opening starts with an empty search. */
  protected changed(state: BrnDialogState): void {
    this.state.set(state);
    this.width.set(this.element.nativeElement.offsetWidth);
    this.query.set('');
    this.search.clear();
  }

  protected type(text: string): void {
    this.query.set(text);
    this.search.runSoon(text);
  }

  protected pick(person: PickedPerson): void {
    // Spartan lets Enter take a disabled row.
    if (person.hit && this.pending()) {
      return;
    }
    this.changed('closed');
    this.picked.emit(person);
  }

  protected clear(): void {
    this.changed('closed');
    this.cleared.emit();
  }

  private taken(personId: string): boolean {
    return personId === this.except() || personId === this.person()?.personId;
  }
}
