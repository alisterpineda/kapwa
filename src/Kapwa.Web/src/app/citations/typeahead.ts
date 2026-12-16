import { Component, ElementRef, OnDestroy, computed, effect, inject, input, output, signal } from '@angular/core';
import { HlmFieldImports } from '@spartan-ng/helm/field';
import { HlmInput } from '@spartan-ng/helm/input';
import { ApiService } from '../core/api.service';
import { SearchHit } from '../core/models';
import { ComboboxList } from '../edit/combobox-list';
import { PickerSearch } from '../edit/picker-search';

let nextId = 0;

/**
 * A search box that looks for records while the user types and offers what it finds in a list beneath, with the
 * combobox roles. An optional last option, such as "New source", reports the typed text instead of a record.
 */
@Component({
  selector: 'app-typeahead',
  imports: [HlmFieldImports, HlmInput],
  host: { class: 'block', '(focusout)': 'onFocusOut($event)' },
  template: `
    <hlm-field>
      <label hlmFieldLabel [for]="inputId">{{ label() }}</label>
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
          [value]="value()"
          [attr.aria-expanded]="open()"
          [attr.aria-controls]="open() ? listId : null"
          [attr.aria-activedescendant]="activeId()"
          (input)="onInput($event)"
          (keydown)="onKeydown($event)"
        />
        @if (open()) {
          <ul
            role="listbox"
            [id]="listId"
            [attr.aria-label]="label()"
            class="bg-popover text-popover-foreground absolute top-full z-10 mt-1 max-h-64 w-full overflow-auto rounded-md border shadow-md"
          >
            @for (option of options(); track $index) {
              <li
                role="option"
                [id]="optionId($index)"
                class="cursor-pointer px-3 py-2 text-sm"
                [class.bg-accent]="active() === $index"
                [attr.aria-selected]="active() === $index"
                (mousedown)="$event.preventDefault()"
                (click)="choose($index)"
              >
                @if (option.hit; as hit) {
                  <span>{{ hit.untrusted.nameAsWritten ?? '(no name)' }}</span>
                  @if (kind() === 'person' && hit.untrusted.writtenAs) {
                    <span class="text-muted-foreground block text-xs">{{ hit.untrusted.writtenAs }}</span>
                  }
                } @else {
                  <span>{{ option.extra }}</span>
                }
              </li>
            }
            @if (options().length === 0) {
              <li class="text-muted-foreground px-3 py-2 text-sm">No matches.</li>
            }
          </ul>
        }
      </div>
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

  private readonly number = nextId++;
  protected readonly inputId = `typeahead-${this.number}`;
  protected readonly listId = `typeahead-${this.number}-list`;

  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly api = inject(ApiService);
  protected readonly searches = signal<PickerSearch | null>(null);

  private readonly typedText = signal<string | null>(null);
  protected readonly value = computed(() => this.typedText() ?? this.text());
  private readonly list = new ComboboxList(this.host.nativeElement);
  private readonly shown = this.list.shown;
  protected readonly active = this.list.active;

  protected readonly options = computed<{ hit: SearchHit | null; extra: string | null }[]>(() => {
    const options = (this.searches()?.hits() ?? []).map((hit) => ({ hit, extra: null }));
    const extra = this.extra();
    return extra === null ? options : [...options, { hit: null, extra }];
  });
  protected readonly open = computed(() => this.shown() && ((this.searches()?.hits() ?? null) !== null || this.extra() !== null));
  protected readonly activeId = computed(() => (this.open() && this.active() >= 0 ? this.optionId(this.active()) : null));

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

  protected optionId(index: number): string {
    return `${this.listId}-${index}`;
  }

  protected onInput(event: Event): void {
    const text = (event.target as HTMLInputElement).value;
    this.typedText.set(text);
    this.active.set(-1);
    this.shown.set(text.trim().length >= 2);
    this.found.runSoon(text);
    this.typed.emit(text);
  }

  protected onKeydown(event: KeyboardEvent): void {
    this.list.keydown(event, this.open(), this.options().length, (index) => this.choose(index));
  }

  protected onFocusOut(event: FocusEvent): void {
    this.list.focusOut(event);
  }

  protected choose(index: number): void {
    const option = this.options()[index];
    if (!option) {
      return;
    }
    this.list.close();
    if (option.hit) {
      this.typedText.set(option.hit.untrusted.nameAsWritten ?? '');
      this.picked.emit(option.hit);
    } else {
      this.extraPicked.emit(this.value());
    }
  }
}
