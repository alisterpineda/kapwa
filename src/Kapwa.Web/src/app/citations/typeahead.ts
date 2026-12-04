import { Component, ElementRef, OnDestroy, computed, effect, inject, input, output, signal } from '@angular/core';
import { HlmInput } from '@spartan-ng/helm/input';
import { HlmLabel } from '@spartan-ng/helm/label';
import { ApiService } from '../core/api.service';
import { SearchHit } from '../core/models';
import { PickerSearch } from '../edit/picker-search';

let nextId = 0;

/**
 * A search box that looks for records while the user types and offers what it finds in a list beneath, with the
 * combobox roles. An optional last option, such as "New source", reports the typed text instead of a record.
 */
@Component({
  selector: 'app-typeahead',
  imports: [HlmInput, HlmLabel],
  host: { class: 'relative block', '(focusout)': 'onFocusOut($event)' },
  template: `
    <label hlmLabel [for]="inputId">{{ label() }}</label>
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
    @if (searches()?.failed()) {
      <p class="text-destructive text-sm" role="alert">The search failed. Try again.</p>
    }
    @if (open()) {
      <ul
        role="listbox"
        [id]="listId"
        [attr.aria-label]="label()"
        class="bg-popover text-popover-foreground absolute z-10 mt-1 max-h-64 w-full overflow-auto rounded-md border shadow-md"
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
  private readonly shown = signal(false);
  protected readonly active = signal(-1);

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
    const count = this.options().length;
    switch (event.key) {
      case 'ArrowDown':
        event.preventDefault();
        if (!this.open() && this.options().length > 0) {
          this.shown.set(true);
        }
        if (count > 0) {
          this.active.update((i) => Math.min(i + 1, count - 1));
        }
        break;
      case 'ArrowUp':
        event.preventDefault();
        this.active.update((i) => Math.max(i - 1, 0));
        break;
      case 'Enter':
        // Enter never reaches the form around the box, which would save it, whether or not a list is open.
        event.preventDefault();
        if (this.open() && this.active() >= 0) {
          this.choose(this.active());
        }
        break;
      case 'Escape':
        if (this.open()) {
          event.preventDefault();
          this.close();
        }
        break;
    }
  }

  protected onFocusOut(event: FocusEvent): void {
    if (!this.host.nativeElement.contains(event.relatedTarget as Node | null)) {
      this.close();
    }
  }

  protected choose(index: number): void {
    const option = this.options()[index];
    if (!option) {
      return;
    }
    this.close();
    if (option.hit) {
      this.typedText.set(option.hit.untrusted.nameAsWritten ?? '');
      this.picked.emit(option.hit);
    } else {
      this.extraPicked.emit(this.value());
    }
  }

  private close(): void {
    this.shown.set(false);
    this.active.set(-1);
  }
}
