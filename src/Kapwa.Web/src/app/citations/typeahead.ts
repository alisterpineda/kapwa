import { Component, OnDestroy, computed, effect, inject, input, output, signal, viewChild } from '@angular/core';
import { BrnAutocomplete } from '@spartan-ng/brain/autocomplete';
import { HlmAutocompleteImports } from '@spartan-ng/helm/autocomplete';
import { HlmFieldImports } from '@spartan-ng/helm/field';
import { ApiService } from '../core/api.service';
import { SearchHit } from '../core/models';
import { PickerSearch } from '../edit/picker-search';
import { SearchList } from '../edit/search-list';

let nextId = 0;

/** A row of the list: a record found, or the optional last row that reports the typed text. */
interface Option {
  hit: SearchHit | null;
  /** The extra option's label. */
  extra: string | null;
  /** The text the extra option reports. */
  text: string;
}

/**
 * A search box that looks for records while the user types and offers what it finds in a list beneath. An optional
 * last option, such as "New source", reports the typed text instead of a record.
 */
@Component({
  selector: 'app-typeahead',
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
                        <span>{{ hit.untrusted.nameAsWritten ?? '(no name)' }}</span>
                        @if (kind() === 'person' && hit.untrusted.writtenAs) {
                          <span class="text-muted-foreground block text-xs">{{ hit.untrusted.writtenAs }}</span>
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
      @if (searches()?.failed()) {
        <hlm-field-error forceShow>The search failed. Try again.</hlm-field-error>
      }
    </hlm-field>
  `,
})
export class Typeahead implements OnDestroy {
  readonly kind = input.required<'person' | 'place' | 'source' | 'repository'>();
  readonly label = input.required<string>();
  readonly placeholder = input('');
  /** The text the box starts with. */
  readonly text = input('');
  /** The label of an optional last option, which reports the typed text. */
  readonly extra = input<string | null>(null);

  readonly picked = output<SearchHit>();
  readonly extraPicked = output<string>();
  readonly typed = output<string>();

  protected readonly inputId = `typeahead-${nextId++}`;

  private readonly api = inject(ApiService);
  private readonly autocomplete = viewChild.required(BrnAutocomplete);
  protected readonly searches = signal<PickerSearch | null>(null);

  /** What the user typed, or null while the box shows the text given. */
  private readonly typedText = signal<string | null>(null);
  protected readonly value = computed(() => this.typedText() ?? this.text());

  /** The records found, then the extra option, which carries the text it reports. */
  protected readonly options = computed<Option[]>(() => {
    const options: Option[] = (this.searches()?.hits() ?? []).map((hit) => ({ hit, extra: null, text: '' }));
    const extra = this.extra();
    return extra === null ? options : [...options, { hit: null, extra, text: this.value() }];
  });
  /** Whether the list has anything to show: two letters or more are typed, and a search has answered or there is an extra option. */
  protected readonly listShown = computed(
    () => this.value().trim().length >= 2 && ((this.searches()?.hits() ?? null) !== null || this.extra() !== null),
  );
  /** Whether a search is still to answer the text in the box; until it does, the records offered are for earlier text and cannot be taken. */
  protected readonly pending = computed(() => this.searches()?.answered() !== this.value().trim());
  protected readonly list = new SearchList(this.autocomplete, this.listShown);

  /** What the box shows once an option is chosen. */
  protected readonly optionText = (option: Option) => (option.hit ? (option.hit.untrusted.nameAsWritten ?? '') : option.text);

  constructor() {
    // When the text given changes, such as the form being replaced, the box follows it instead of what was typed.
    effect(() => {
      this.text();
      this.typedText.set(null);
    });
  }

  ngOnDestroy(): void {
    this.searches()?.cancel();
  }

  /** The search, made on first use because its kind is an input. */
  private get found(): PickerSearch {
    let search = this.searches();
    if (!search) {
      search = new PickerSearch(this.api, this.kind());
      this.searches.set(search);
    }
    return search;
  }

  protected onSearch(text: string): void {
    this.typedText.set(text);
    // Nothing is highlighted until the arrow keys reach it, so Enter takes no row the new text has not offered.
    this.autocomplete().keyManager.setActiveItem(-1);
    this.found.runSoon(text);
    this.typed.emit(text);
  }

  protected choose(option: Option | null | undefined): void {
    if (!option) {
      return;
    }
    if (option.hit) {
      this.typedText.set(option.hit.untrusted.nameAsWritten ?? '');
      this.picked.emit(option.hit);
    } else {
      this.extraPicked.emit(option.text);
    }
  }
}
