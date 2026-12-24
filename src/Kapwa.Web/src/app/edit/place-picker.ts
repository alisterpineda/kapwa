import { Component, Injector, OnDestroy, afterNextRender, computed, effect, inject, input, model, signal, viewChild } from '@angular/core';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideMapPin, lucidePlus, lucideX } from '@ng-icons/lucide';
import { BrnAutocomplete } from '@spartan-ng/brain/autocomplete';
import { HlmAutocompleteImports } from '@spartan-ng/helm/autocomplete';
import { HlmBadge } from '@spartan-ng/helm/badge';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmFieldImports } from '@spartan-ng/helm/field';
import { Observable, map, tap } from 'rxjs';
import { ApiService } from '../core/api.service';
import { EditService } from '../core/edit.service';
import { PlacePathMatch } from '../core/models';
import { PlaceChoice, existingPlace, placeName, placePath, resolvePlace } from './place-choice';
import { PickerSearch, TypedSearch } from './picker-search';
import { SearchList } from './search-list';

let nextId = 0;

/**
 * Picks a place by typing its name: the list beneath offers the places of that name, each with the places it sits in,
 * and a last option to create it. Typing the places it sits in after commas, most specific first, as in "Tinago,
 * Maribojoc, Bohol", finds the deepest of them that exists and offers to create the rest below it. Nothing is written:
 * the form around the picker binds `value` and creates new places when it saves, with `resolve()` or `resolvePlaces`.
 */
@Component({
  selector: 'app-place-picker',
  imports: [NgIcon, HlmAutocompleteImports, HlmBadge, HlmButton, HlmFieldImports],
  providers: [provideIcons({ lucideMapPin, lucidePlus, lucideX })],
  host: { class: 'block' },
  template: `
    <hlm-field>
      <label hlmFieldLabel [for]="inputId">{{ label() }}</label>
      @if (value(); as chosen) {
        <div class="picked border-input flex min-h-8 items-center gap-2 rounded-lg border py-0.5 pr-1 pl-2.5">
          <ng-icon name="lucideMapPin" size="16" class="text-muted-foreground shrink-0" aria-hidden="true" />
          <div class="grid min-w-0 flex-1 text-sm">
            <span class="flex items-center gap-2">
              <span class="picked-name truncate">{{ nameOf(chosen) }}</span>
              @if (chosen.kind === 'new') {
                <span hlmBadge variant="secondary">New</span>
              }
            </span>
            @if (pathOf(chosen); as path) {
              <span class="picked-path text-muted-foreground truncate text-xs">{{ path }}</span>
            }
          </div>
          <button hlmBtn type="button" variant="ghost" size="icon-xs" class="clear" aria-label="Clear the place" (click)="clear()">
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
                <div hlmAutocompleteList [aria-label]="label()">
                  @for (option of options(); track $index) {
                    <hlm-autocomplete-item [value]="option" [disabled]="pending()" class="items-start" [class.create]="option.kind === 'new'">
                      <ng-icon [name]="option.kind === 'new' ? 'lucidePlus' : 'lucideMapPin'" size="16" class="text-muted-foreground mt-0.5" aria-hidden="true" />
                      <span class="grid min-w-0">
                        @if (option.kind === 'new') {
                          <span>Create “{{ nameOf(option) }}”</span>
                          <span class="text-muted-foreground text-xs">{{ pathOf(option) || 'At the top level' }}</span>
                        } @else {
                          <span>{{ nameOf(option) }}</span>
                          @if (option.kind === 'place' && option.writtenAs) {
                            <span class="also-written text-muted-foreground text-xs">also written {{ option.writtenAs }}</span>
                          }
                          @if (pathOf(option); as path) {
                            <span class="text-muted-foreground text-xs">{{ path }}</span>
                          }
                        }
                      </span>
                    </hlm-autocomplete-item>
                  }
                </div>
                <hlm-autocomplete-empty>No places match.</hlm-autocomplete-empty>
                @if (!typedPath() && allowNew()) {
                  <p class="hint text-muted-foreground border-t px-3 py-2 text-xs">
                    Add the places it sits in after commas, as in “Tinago, Maribojoc, Bohol”.
                  </p>
                }
              </hlm-autocomplete-content>
            }
          </ng-template>
        </hlm-autocomplete>
        @if (failed()) {
          <hlm-field-error forceShow>The search failed. Try again.</hlm-field-error>
        }
      }
    </hlm-field>
  `,
})
export class PlacePicker implements OnDestroy {
  /** What the box is called, such as "Place" or "Inside". */
  readonly label = input('Place');
  /** Whether the list offers to create places that do not exist yet; a picker for existing places only turns it off. */
  readonly allowNew = input(true);
  /** The place chosen, or none. */
  readonly value = model<PlaceChoice | null>(null);

  protected readonly inputId = `place-picker-${nextId++}`;
  protected readonly placeholder = computed(() => (this.allowNew() ? 'Search places, or type a new one' : 'Search places'));

  private readonly api = inject(ApiService);
  private readonly edits = inject(EditService);
  private readonly injector = inject(Injector);
  private readonly autocomplete = viewChild(BrnAutocomplete);

  /** Places found by name, for text without commas. */
  private readonly byName = new PickerSearch(this.api, 'place');
  /** Readings of a path, for text with commas. */
  private readonly byPath = new TypedSearch<PlacePathMatch>((q) =>
    this.api.matchPlacePath(q).pipe(map(({ matches }) => ({ results: matches, truncated: false }))),
  );

  protected readonly text = signal('');
  protected readonly typedPath = computed(() => this.text().includes(','));
  /** The search that answers the text as typed now. */
  private readonly search = computed(() => (this.typedPath() ? this.byPath : this.byName));
  protected readonly failed = computed(() => this.byName.failed() || this.byPath.failed());

  protected readonly options = computed<PlaceChoice[]>(() => {
    if (this.typedPath()) {
      const matches = this.byPath.hits() ?? [];
      const found = matches
        .filter((m) => m.placeId !== null && m.untrusted.newNames.length === 0)
        .map((m) => existingPlace(m.placeId!, m.untrusted.placeNames[0], m.untrusted.placeNames.slice(1), m.untrusted.writtenAs));
      const created: PlaceChoice[] = matches
        .filter((m) => m.untrusted.newNames.length > 0)
        .map((m) => ({ kind: 'new', parentPlaceId: m.placeId, parentNames: m.untrusted.placeNames, names: m.untrusted.newNames }));
      return this.allowNew() ? [...found, ...created] : found;
    }
    const hits = this.byName.hits();
    if (hits === null) {
      return [];
    }
    const found = hits.map((hit) => existingPlace(hit.id, hit.untrusted.nameAsWritten ?? '', hit.untrusted.parentNames ?? [], hit.untrusted.writtenAs));
    return this.allowNew() ? [...found, { kind: 'new', parentPlaceId: null, parentNames: [], names: [this.text().trim()] }] : found;
  });

  /** Whether the list has anything to show: two letters or more are typed, and a search has answered since. */
  protected readonly listShown = computed(() => this.text().trim().length >= 2 && this.search().hits() !== null);
  /**
   * Whether a search is still to answer the text in the box. Until it does, the options are for earlier text, so none
   * can be taken: Enter would otherwise take a place for text no longer there.
   */
  protected readonly pending = computed(() => this.search().answered() !== this.text().trim());
  protected readonly list = new SearchList(this.autocomplete, this.listShown);

  protected readonly nameOf = placeName;
  protected readonly pathOf = placePath;

  constructor() {
    // Spartan highlights the first row as the text changes, but the search answers a moment later, and until then the
    // rows cannot be taken. Once the answer is drawn, its first row is highlighted, for Enter to take.
    effect(() => {
      if (!this.listShown() || this.pending()) {
        return;
      }
      afterNextRender(
        () => {
          const autocomplete = this.autocomplete();
          if (autocomplete?.isExpanded()) {
            autocomplete.keyManager.setFirstItemActive();
          }
        },
        { injector: this.injector },
      );
    });
  }

  ngOnDestroy(): void {
    this.byName.cancel();
    this.byPath.cancel();
  }

  /**
   * The chosen place's ID, or null when none is chosen. New places are created first, in one write, and the picker
   * then holds the last of them, so that saving again does not create them twice.
   */
  resolve(): Observable<string | null> {
    return resolvePlace(this.value(), (names, parentPlaceId) => this.edits.createPlacePath(names, parentPlaceId)).pipe(
      tap((place) => this.value.set(place)),
      map((place) => (place?.kind === 'place' ? place.id : null)),
    );
  }

  /**
   * What has been entered, as plain data: the chosen place's ID, or what a chosen new place would be created from, or
   * else the text typed in the box, or null when there is none.
   */
  entered(): string | { parentPlaceId: string | null; names: string[] } | null {
    const chosen = this.value();
    if (!chosen) {
      return this.text().trim() || null;
    }
    return chosen.kind === 'place' ? chosen.id : { parentPlaceId: chosen.parentPlaceId, names: chosen.names };
  }

  protected onSearch(text: string): void {
    this.text.set(text);
    const q = text.trim();
    if (q.includes(',')) {
      this.byName.clear();
      this.byPath.runSoon(q);
    } else {
      this.byPath.clear();
      this.byName.runSoon(q);
    }
  }

  protected choose(option: PlaceChoice | null | undefined): void {
    if (!option) {
      return;
    }
    this.value.set(option);
    this.reset();
  }

  protected clear(): void {
    this.value.set(null);
    this.reset();
    afterNextRender(() => document.getElementById(this.inputId)?.focus(), { injector: this.injector });
  }

  private reset(): void {
    this.text.set('');
    this.byName.clear();
    this.byPath.clear();
  }
}
