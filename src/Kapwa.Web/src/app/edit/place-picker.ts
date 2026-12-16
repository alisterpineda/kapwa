import { Component, ElementRef, Injector, OnDestroy, afterNextRender, computed, inject, input, model, signal } from '@angular/core';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideMapPin, lucidePlus, lucideX } from '@ng-icons/lucide';
import { HlmBadge } from '@spartan-ng/helm/badge';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmFieldImports } from '@spartan-ng/helm/field';
import { HlmInput } from '@spartan-ng/helm/input';
import { Observable, map, tap } from 'rxjs';
import { ApiService } from '../core/api.service';
import { EditService } from '../core/edit.service';
import { PlacePathMatch } from '../core/models';
import { ComboboxList } from './combobox-list';
import { PlaceChoice, existingPlace, placeName, placePath, resolvePlace } from './place-choice';
import { PickerSearch, TypedSearch } from './picker-search';

let nextId = 0;

/**
 * Picks a place by typing its name: the list beneath offers the places of that name, each with the places it sits in,
 * and a last option to create it. Typing the places it sits in after commas, most specific first, as in "Tinago,
 * Maribojoc, Bohol", finds the deepest of them that exists and offers to create the rest below it. Nothing is written:
 * the form around the picker binds `value` and creates new places when it saves, with `resolve()` or `resolvePlaces`.
 */
@Component({
  selector: 'app-place-picker',
  imports: [NgIcon, HlmBadge, HlmButton, HlmFieldImports, HlmInput],
  providers: [provideIcons({ lucideMapPin, lucidePlus, lucideX })],
  host: { class: 'block', '(focusout)': 'list.focusOut($event)' },
  template: `
    <hlm-field>
      <label hlmFieldLabel [for]="inputId">{{ label() }}</label>
      @if (value(); as chosen) {
        <div class="picked border-input flex min-h-9 items-center gap-2 rounded-md border py-1 pr-1 pl-2.5 shadow-xs">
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
          <button hlmBtn type="button" variant="ghost" size="icon-sm" class="clear" aria-label="Clear the place" (click)="clear()">
            <ng-icon name="lucideX" size="16" aria-hidden="true" />
          </button>
        </div>
      } @else {
        <div class="relative">
          <input
            hlmInput
            class="w-full"
            type="text"
            role="combobox"
            autocomplete="off"
            aria-autocomplete="list"
            [id]="inputId"
            [placeholder]="placeholder()"
            [value]="text()"
            [attr.aria-expanded]="open()"
            [attr.aria-controls]="open() ? listId : null"
            [attr.aria-activedescendant]="activeId()"
            (input)="onInput($event)"
            (keydown)="onKeydown($event)"
          />
          @if (open()) {
            <div class="bg-popover text-popover-foreground absolute top-full z-10 mt-1 w-full overflow-hidden rounded-md border shadow-md">
              <ul role="listbox" [id]="listId" [attr.aria-label]="label()" class="max-h-64 overflow-auto p-1">
                @for (option of options(); track $index) {
                  <li
                    role="option"
                    [id]="optionId($index)"
                    class="flex cursor-pointer items-start gap-2 rounded-sm px-2 py-1.5 text-sm"
                    [class.bg-accent]="active() === $index"
                    [class.create]="option.kind === 'new'"
                    [attr.aria-selected]="active() === $index"
                    (mousedown)="$event.preventDefault()"
                    (mouseenter)="active.set($index)"
                    (click)="choose($index)"
                  >
                    <ng-icon
                      [name]="option.kind === 'new' ? 'lucidePlus' : 'lucideMapPin'"
                      size="16"
                      class="text-muted-foreground mt-0.5 shrink-0"
                      aria-hidden="true"
                    />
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
                  </li>
                }
              </ul>
              @if (!typedPath() && allowNew()) {
                <p class="hint text-muted-foreground border-t px-3 py-2 text-xs">
                  Add the places it sits in after commas, as in “Tinago, Maribojoc, Bohol”.
                </p>
              }
            </div>
          }
        </div>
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

  private readonly number = nextId++;
  protected readonly inputId = `place-picker-${this.number}`;
  protected readonly listId = `place-picker-${this.number}-list`;
  protected readonly placeholder = computed(() => (this.allowNew() ? 'Search places, or type a new one' : 'Search places'));

  private readonly api = inject(ApiService);
  private readonly edits = inject(EditService);
  private readonly injector = inject(Injector);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);

  /** Places found by name, for text without commas. */
  private readonly byName = new PickerSearch(this.api, 'place');
  /** Readings of a path, for text with commas. */
  private readonly byPath = new TypedSearch<PlacePathMatch>((q) =>
    this.api.matchPlacePath(q).pipe(map(({ matches }) => ({ results: matches, truncated: false }))),
  );

  protected readonly text = signal('');
  protected readonly typedPath = computed(() => this.text().includes(','));
  protected readonly list = new ComboboxList(this.host.nativeElement);
  protected readonly active = this.list.active;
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

  /** Whether the options answer the text as typed now. */
  private readonly current = computed(() => (this.typedPath() ? this.byPath : this.byName).answered() === this.text().trim());

  protected readonly open = computed(() => this.list.shown() && this.options().length > 0);
  protected readonly activeId = computed(() => (this.open() && this.active() >= 0 ? this.optionId(this.active()) : null));

  protected readonly nameOf = placeName;
  protected readonly pathOf = placePath;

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

  protected optionId(index: number): string {
    return `${this.listId}-${index}`;
  }

  protected onInput(event: Event): void {
    const text = (event.target as HTMLInputElement).value;
    this.text.set(text);
    this.active.set(-1);
    const q = text.trim();
    this.list.shown.set(q.length >= 2);
    if (q.includes(',')) {
      this.byName.clear();
      this.byPath.runSoon(q);
    } else {
      this.byPath.clear();
      this.byName.runSoon(q);
    }
  }

  protected onKeydown(event: KeyboardEvent): void {
    // Enter with nothing highlighted takes the first option, which is the best match, but only once the search has
    // answered what is typed now: until then the options are for earlier text.
    if (event.key === 'Enter' && this.open() && this.active() < 0) {
      event.preventDefault();
      if (this.current()) {
        this.choose(0);
      }
      return;
    }
    this.list.keydown(event, this.open(), this.options().length, (index) => this.choose(index));
  }

  protected choose(index: number): void {
    const option = this.options()[index];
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
    this.list.close();
    this.text.set('');
    this.byName.clear();
    this.byPath.clear();
  }
}
