import { Component, OnDestroy, computed, effect, input, output, signal, viewChild } from '@angular/core';
import { BrnAutocomplete } from '@spartan-ng/brain/autocomplete';
import { HlmAutocompleteImports } from '@spartan-ng/helm/autocomplete';
import { HlmFieldImports } from '@spartan-ng/helm/field';
import { TypedSearch } from './picker-search';
import { SearchList } from './search-list';

let nextId = 0;

/** A row of the list: something found, or the optional last row that reports the typed text. */
interface Option<T> {
  hit: T | null;
  /** The extra option's label. */
  extra: string | null;
  /** The text the extra option reports. */
  text: string;
}

/**
 * A labelled box that runs `search` while the user types and offers what it finds in a list beneath, each by its title
 * with an optional line under it. An optional last option, such as "New source", reports the typed text instead.
 * `Typeahead` and the memo picker are this box over their own searches.
 */
@Component({
  selector: 'app-search-box',
  imports: [HlmAutocompleteImports, HlmFieldImports],
  host: { class: 'block' },
  template: `
    <hlm-field>
      <label hlmFieldLabel [for]="inputId">{{ label() }}</label>
      <hlm-autocomplete
        [search]="value()"
        [itemToString]="optionText"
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
                  <hlm-autocomplete-item [value]="option" [disabled]="option.hit !== null && pending()">
                    @if (option.hit; as hit) {
                      <span class="min-w-0">
                        <span>{{ titleOf()(hit) || '(no name)' }}</span>
                        @if (metaOf()(hit); as meta) {
                          <span class="text-muted-foreground block text-xs">{{ meta }}</span>
                        }
                      </span>
                    } @else {
                      {{ option.extra }}
                    }
                  </hlm-autocomplete-item>
                }
              </div>
              <hlm-autocomplete-empty>No matches.</hlm-autocomplete-empty>
            </hlm-autocomplete-content>
          }
        </ng-template>
      </hlm-autocomplete>
      <ng-content />
      @if (search().failed()) {
        <hlm-field-error forceShow>The search failed. Try again.</hlm-field-error>
      }
    </hlm-field>
  `,
})
export class SearchBox<T extends object> implements OnDestroy {
  readonly search = input.required<TypedSearch<T>>();
  readonly label = input.required<string>();
  readonly placeholder = input('');
  /** What a hit is called, in the list and in the box once it is chosen. */
  readonly titleOf = input.required<(hit: T) => string>();
  /** The line under a hit's title, or nothing for none. */
  readonly metaOf = input<(hit: T) => string | null>(() => null);
  /** The text the box starts with. */
  readonly text = input('');
  /** The label of an optional last option, which reports the typed text. */
  readonly extra = input<string | null>(null);

  readonly picked = output<T>();
  readonly extraPicked = output<string>();
  /** Fires when the user types, so what was picked no longer shows. */
  readonly typed = output<string>();

  protected readonly inputId = `search-box-${nextId++}`;

  private readonly autocomplete = viewChild.required(BrnAutocomplete);

  /** What the user typed, or null while the box shows the text given. */
  private readonly typedText = signal<string | null>(null);
  protected readonly value = computed(() => this.typedText() ?? this.text());

  /** What was found, then the extra option, which carries the text it reports. */
  protected readonly options = computed<Option<T>[]>(() => {
    const options: Option<T>[] = (this.search().hits() ?? []).map((hit) => ({ hit, extra: null, text: '' }));
    const extra = this.extra();
    return extra === null ? options : [...options, { hit: null, extra, text: this.value() }];
  });
  /** Whether the list has anything to show: two letters or more are typed, and a search has answered or there is an extra option. */
  protected readonly listShown = computed(
    () => this.value().trim().length >= 2 && (this.search().hits() !== null || this.extra() !== null),
  );
  /** Whether a search is still to answer the text in the box; until it does, the hits offered are for earlier text and cannot be taken. */
  protected readonly pending = computed(() => this.search().answered() !== this.value().trim());
  protected readonly list = new SearchList(this.autocomplete, this.listShown);

  /** What the box shows once an option is chosen. */
  protected readonly optionText = (option: Option<T>) => (option.hit ? this.titleOf()(option.hit) : option.text);

  constructor() {
    // When the text given changes, such as the form being replaced, the box follows it instead of what was typed.
    effect(() => {
      this.text();
      this.typedText.set(null);
    });
  }

  ngOnDestroy(): void {
    this.search().cancel();
  }

  protected onSearch(text: string): void {
    this.typedText.set(text);
    // Nothing is highlighted until the arrow keys reach it, so Enter takes no row the new text has not offered.
    this.autocomplete().keyManager.setActiveItem(-1);
    this.search().runSoon(text);
    this.typed.emit(text);
  }

  protected choose(option: Option<T> | null | undefined): void {
    if (!option) {
      return;
    }
    if (option.hit) {
      this.typedText.set(this.titleOf()(option.hit));
      this.picked.emit(option.hit);
    } else {
      this.extraPicked.emit(option.text);
    }
  }
}
