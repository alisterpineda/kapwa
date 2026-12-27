import { Component, ElementRef, Injector, OnDestroy, afterNextRender, computed, inject, input, output, signal, viewChild } from '@angular/core';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucidePlus, lucideUser, lucideX } from '@ng-icons/lucide';
import { BrnAutocomplete } from '@spartan-ng/brain/autocomplete';
import { HlmAutocompleteImports } from '@spartan-ng/helm/autocomplete';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmFieldImports } from '@spartan-ng/helm/field';
import { ApiService } from '../core/api.service';
import { unnamedPersonName } from '../core/labels';
import { NewPerson, SearchHit } from '../core/models';
import { hitDetails } from '../persons/person-lines';
import type { PersonToName } from './new-citation-dialog';
import { PersonForm } from './person-form';
import { PickerSearch } from './picker-search';
import { SearchList, highlightFirstAnswer } from './search-list';

/** A row of the list: a person the search found, or the choice to describe a new one. */
type PersonOption = { kind: 'person'; hit: SearchHit } | { kind: 'new' };

let nextId = 0;

/**
 * Picks a person by typing their name: the list beneath offers the people a search finds, each with what tells them from
 * others of the name, and, when `describes` allows it, a last option to describe a new person, whose name starts as typed.
 * It sends no write; the dialog around it asks for `value()` when the user saves.
 */
@Component({
  selector: 'app-person-picker',
  imports: [NgIcon, HlmAutocompleteImports, HlmButton, HlmFieldImports, PersonForm],
  providers: [provideIcons({ lucidePlus, lucideUser, lucideX })],
  host: { class: 'block' },
  template: `
    @if (creating()) {
      <div class="grid gap-3">
        <div class="flex items-center justify-between gap-2">
          <p class="text-sm font-medium">New person</p>
          <button hlmBtn type="button" variant="ghost" size="icon-xs" class="back" aria-label="Back to searching" (click)="back()">
            <ng-icon name="lucideX" size="16" aria-hidden="true" />
          </button>
        </div>
        <app-person-form [name]="typed()" />
      </div>
    } @else {
      <hlm-field>
        <label hlmFieldLabel [for]="inputId">{{ label() }}</label>
        @if (chosen(); as hit) {
          <div class="picked border-input flex min-h-8 items-center gap-2 rounded-lg border py-0.5 pr-1 pl-2.5">
            <ng-icon name="lucideUser" size="16" class="text-muted-foreground shrink-0" aria-hidden="true" />
            <div class="grid min-w-0 flex-1 text-sm">
              <span class="picked-name truncate">{{ nameOf(hit) }}</span>
              @if (detailsOf(hit); as line) {
                <span class="picked-details text-muted-foreground truncate text-xs">{{ line }}</span>
              }
            </div>
            <button hlmBtn type="button" variant="ghost" size="icon-xs" class="clear" aria-label="Clear the person" (click)="clear()">
              <ng-icon name="lucideX" size="16" aria-hidden="true" />
            </button>
          </div>
        } @else {
          <hlm-autocomplete
            autoHighlight
            [search]="text()"
            (searchChange)="onSearch($event)"
            (valueChange)="choose($event)"
            (stateChanged)="list.stateChanged($event)"
          >
            <hlm-autocomplete-input [inputId]="inputId" [placeholder]="placeholder()" />
            <ng-template hlmAutocompletePortal>
              @if (listShown()) {
                <hlm-autocomplete-content>
                  @if (noOne()) {
                    <p class="text-muted-foreground px-3 py-2 text-sm">No one in the tree by that name.</p>
                  }
                  <div hlmAutocompleteList [aria-label]="label()">
                    @for (option of options(); track $index) {
                      <hlm-autocomplete-item [value]="option" [disabled]="pending()" class="items-start">
                        <ng-icon [name]="option.kind === 'new' ? 'lucidePlus' : 'lucideUser'" size="16" class="text-muted-foreground mt-0.5" aria-hidden="true" />
                        <span class="grid min-w-0">
                          @if (option.kind === 'new') {
                            <span>Add “{{ typed() }}” as a new person</span>
                          } @else {
                            <span>{{ nameOf(option.hit) }}</span>
                            @if (option.hit.untrusted.writtenAs; as writtenAs) {
                              <span class="also-written text-muted-foreground text-xs">also written {{ writtenAs }}</span>
                            }
                            @if (detailsOf(option.hit); as line) {
                              <span class="text-muted-foreground text-xs">{{ line }}</span>
                            }
                          }
                        </span>
                      </hlm-autocomplete-item>
                    }
                  </div>
                  @if (search.truncated()) {
                    <p class="text-muted-foreground border-t px-3 py-2 text-xs">More matches than shown. Narrow the search.</p>
                  }
                </hlm-autocomplete-content>
              }
            </ng-template>
          </hlm-autocomplete>
          @if (search.failed()) {
            <hlm-field-error forceShow>The search failed. Try again.</hlm-field-error>
          }
        }
      </hlm-field>
    }
  `,
})
export class PersonPicker implements OnDestroy {
  /** What the box is called. */
  readonly label = input('Person');
  /** Whether the user may describe a new person; without it only a person in the tree can be chosen. */
  readonly describes = input(true);
  /** The ID of a person left out of the hits, or null to show them all. */
  readonly except = input<string | null>(null);
  /** The hit the user chose. */
  readonly picked = output<SearchHit>();

  protected readonly inputId = `person-search-${nextId++}`;
  protected readonly placeholder = computed(() => (this.describes() ? 'Search people, or type a new name' : 'Search people by name'));

  private readonly injector = inject(Injector);
  private readonly element = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly autocomplete = viewChild(BrnAutocomplete);
  private readonly form = viewChild(PersonForm);

  protected readonly search = new PickerSearch(inject(ApiService), 'person');
  protected readonly text = signal('');
  protected readonly typed = computed(() => this.text().trim());
  /** Whether the user is describing a new person, not choosing a found one. */
  protected readonly creating = signal(false);
  protected readonly chosen = signal<SearchHit | null>(null);

  /** The hits of the last search but the one left out, or null before the first search answers. */
  protected readonly hits = computed(() => this.search.hits()?.filter((hit) => hit.id !== this.except()) ?? null);
  protected readonly options = computed<PersonOption[]>(() => {
    const hits = this.hits();
    if (hits === null) {
      return [];
    }
    const found: PersonOption[] = hits.map((hit) => ({ kind: 'person', hit }));
    return this.describes() ? [...found, { kind: 'new' }] : found;
  });

  /**
   * Whether a search is still to answer the text in the box. Until it does, the options are for earlier text, so none
   * can be taken: Enter would otherwise take a person for text no longer there.
   */
  protected readonly pending = computed(() => this.search.answered() !== this.typed());
  /** Whether the search for the text in the box found nobody. */
  protected readonly noOne = computed(() => !this.pending() && this.hits()?.length === 0);
  /** Whether the list has anything to show: two letters or more are typed, and there are options or an answer that there are none. */
  protected readonly listShown = computed(() => this.typed().length >= 2 && (this.options().length > 0 || this.noOne()));
  protected readonly list = new SearchList(this.autocomplete, this.listShown);

  protected readonly detailsOf = hitDetails;

  constructor() {
    highlightFirstAnswer(this.autocomplete, () => this.listShown() && !this.pending());
  }

  ngOnDestroy(): void {
    this.search.cancel();
  }

  /** The person the user chose or described, or null while none is: nothing chosen, or a new person with no name. */
  value(): { personId: string } | { person: NewPerson } | null {
    if (this.creating()) {
      const person = this.form()?.value();
      return person ? { person } : null;
    }
    const hit = this.chosen();
    return hit ? { personId: hit.id } : null;
  }

  /**
   * What has been entered, as plain data: the chosen person's ID, or what was typed of a new person while one is
   * described, or null while neither is. A search in the box is nothing entered.
   */
  entered() {
    if (this.creating()) {
      return this.form()?.entered() ?? null;
    }
    return this.chosen()?.id ?? null;
  }

  /** The person in the tree the user chose, with their name, or null while none is or a new person is described. */
  chosenPerson(): PersonToName | null {
    const hit = this.creating() ? null : this.chosen();
    return hit ? { id: hit.id, name: this.nameOf(hit) } : null;
  }

  protected nameOf(hit: SearchHit): string {
    return hit.untrusted.nameAsWritten ?? unnamedPersonName;
  }

  protected onSearch(text: string): void {
    this.text.set(text);
    this.search.runSoon(text);
  }

  protected choose(option: PersonOption | null | undefined): void {
    if (!option) {
      return;
    }
    if (option.kind === 'new') {
      this.creating.set(true);
      this.focus(() => this.element.nativeElement.querySelector<HTMLElement>('#person-name'));
      return;
    }
    this.chosen.set(option.hit);
    this.reset();
    this.picked.emit(option.hit);
  }

  protected clear(): void {
    this.chosen.set(null);
    this.reset();
    this.focusBox();
  }

  /** Leaves the new person for the search, which still holds what was typed. */
  protected back(): void {
    this.creating.set(false);
    this.focusBox();
  }

  private reset(): void {
    this.text.set('');
    this.search.clear();
  }

  private focusBox(): void {
    this.focus(() => document.getElementById(this.inputId));
  }

  /** Puts the cursor in the box that `find` gives once it is drawn. */
  private focus(find: () => HTMLElement | null): void {
    afterNextRender(() => find()?.focus(), { injector: this.injector });
  }
}
