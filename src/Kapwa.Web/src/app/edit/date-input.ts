import { Component, ElementRef, Injector, afterNextRender, computed, effect, forwardRef, inject, input, output, signal, viewChild } from '@angular/core';
import { ControlValueAccessor, NG_VALUE_ACCESSOR } from '@angular/forms';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideCheck, lucideChevronDown, lucideX } from '@ng-icons/lucide';
import { HlmDropdownMenuImports } from '@spartan-ng/helm/dropdown-menu';
import { HlmInputGroupImports } from '@spartan-ng/helm/input-group';
import {
  DatePrecision,
  DateQualifier,
  composeDate,
  dateQualifiers,
  decomposeDate,
  detectDateShortcut,
  isPlausibleDatePrefix,
} from '../core/dates';
import { HlmFieldImports } from '@spartan-ng/helm/field';

const precisionLabels: Record<DatePrecision, string | null> = {
  year: 'Year only',
  month: 'Month & year',
  day: null,
};

/**
 * Smart genealogy date input with an embedded qualifier selector (Exact, About, Before, After, Between),
 * inline shortcut detection (~, abt, <, bef, >, aft, 1915–1918), forgiving date parsing (e.g. "Dec 12, 1916"),
 * a one-click clear button, and a calm live preview beneath the field. Works with both Reactive Forms
 * (`formControlName`) and `[value]`/`(valueChange)`.
 */
@Component({
  selector: 'app-date-input',
  imports: [HlmFieldImports, HlmDropdownMenuImports, HlmInputGroupImports, NgIcon],
  providers: [
    provideIcons({ lucideCheck, lucideChevronDown, lucideX }),
    {
      provide: NG_VALUE_ACCESSOR,
      useExisting: forwardRef(() => DateInput),
      multi: true,
    },
  ],
  host: { class: 'grid gap-1.5' },
  template: `
    <div
      #group
      hlmInputGroup
      [attr.data-disabled]="disabled() ? 'true' : null"
      (focusin)="onFocusIn()"
      (focusout)="onFocusOut($event)"
    >
      <div hlmInputGroupAddon align="inline-start" class="border-input/70 border-r pe-1.5">
        <button
          hlmInputGroupButton
          type="button"
          size="xs"
          data-date-qualifier
          aria-label="Date qualifier"
          [disabled]="disabled()"
          [class]="qualifier() === 'exact' ? 'text-muted-foreground hover:text-foreground' : 'text-foreground font-medium'"
          [hlmDropdownMenuTrigger]="qualifierMenu"
          align="start"
        >
          <span>{{ qualifierLabel() }}</span>
          <ng-icon name="lucideChevronDown" class="opacity-60" />
        </button>
      </div>

      <input
        #startInput
        hlmInputGroupInput
        class="ps-2.5!"
        type="text"
        autocomplete="off"
        [id]="inputId()"
        [disabled]="disabled()"
        [attr.data-matches-spartan-invalid]="showError() ? 'true' : null"
        [placeholder]="qualifier() === 'between' ? 'From (e.g. 1915)' : '1916, Dec 1916, or 12 Dec 1916'"
        [value]="start()"
        (input)="onStartInput($event)"
        (keydown)="onStartKeydown($event)"
      />

      @if (qualifier() === 'between') {
        <span class="text-muted-foreground select-none px-1 text-sm" aria-hidden="true">–</span>
        <input
          #endInput
          hlmInputGroupInput
          type="text"
          autocomplete="off"
          class="ps-1.5"
          data-date-end
          aria-label="End date"
          placeholder="To (e.g. 1918)"
          [disabled]="disabled()"
          [attr.data-matches-spartan-invalid]="showError() ? 'true' : null"
          [value]="end()"
          (input)="onEndInput($event)"
          (keydown)="onEndKeydown($event)"
        />
      }

      @if (hasContent() && !disabled()) {
        <div hlmInputGroupAddon align="inline-end">
          <button
            hlmInputGroupButton
            type="button"
            size="icon-xs"
            data-date-clear
            aria-label="Clear date"
            class="text-muted-foreground hover:text-foreground"
            (click)="clear()"
          >
            <ng-icon name="lucideX" />
          </button>
        </div>
      }
    </div>

    @if (composed().readable; as shown) {
      <p class="text-muted-foreground flex flex-wrap items-center gap-x-1.5 text-sm" data-date-preview>
        <span>Shown as {{ shown }}</span>
        @if (precisionLabel(); as precision) {
          <span aria-hidden="true">·</span>
          <span>{{ precision }}</span>
        }
      </p>
    } @else if (showError()) {
      <hlm-field-error forceShow data-date-error>{{ composed().error }}</hlm-field-error>
    } @else if (typingHint(); as hint) {
      <p class="text-muted-foreground text-sm" data-date-hint>{{ hint }}</p>
    }

    <ng-template #qualifierMenu>
      <hlm-dropdown-menu class="w-52">
        @for (option of qualifiers; track option.value) {
          <button
            hlmDropdownMenuItem
            type="button"
            class="flex items-center justify-between gap-2"
            (triggered)="pickQualifier(option.value)"
          >
            <span class="flex items-center gap-2">
              <ng-icon name="lucideCheck" class="size-3.5" [class.opacity-0]="qualifier() !== option.value" />
              <span>{{ option.label }}</span>
            </span>
            <span class="text-muted-foreground text-xs">{{ option.hint }}</span>
          </button>
        }
      </hlm-dropdown-menu>
    </ng-template>
  `,
})
export class DateInput implements ControlValueAccessor {
  /** ID applied to the primary text input so an external `<label for="...">` binds to it. */
  readonly inputId = input<string>('date');
  /** Controlled value when used outside Reactive Forms. */
  readonly value = input<string | undefined>(undefined);
  /** Forces any inline error to show even while the user is mid-typing (e.g. after a blocked submit). */
  readonly forceError = input(false);
  /** Emits the composed server-compatible date string on every change. */
  readonly valueChange = output<string>();

  private readonly injector = inject(Injector);
  private readonly group = viewChild.required<ElementRef<HTMLElement>>('group');
  private readonly startInput = viewChild<ElementRef<HTMLInputElement>>('startInput');
  private readonly endInput = viewChild<ElementRef<HTMLInputElement>>('endInput');

  protected readonly qualifiers = dateQualifiers;
  protected readonly qualifier = signal<DateQualifier>('exact');
  protected readonly start = signal('');
  protected readonly end = signal('');
  protected readonly disabled = signal(false);
  protected readonly focused = signal(false);
  protected readonly blurred = signal(false);

  protected readonly qualifierLabel = computed(
    () => dateQualifiers.find((q) => q.value === this.qualifier())?.label ?? 'Exact',
  );
  protected readonly hasContent = computed(
    () => this.start() !== '' || this.end() !== '' || this.qualifier() !== 'exact',
  );
  protected readonly composed = computed(() => composeDate(this.qualifier(), this.start(), this.end()));
  protected readonly precisionLabel = computed(() => {
    const precision = this.composed().precision;
    return precision ? precisionLabels[precision] : null;
  });

  /** Whether the user is actively typing a plausible partial date (so we keep feedback calm instead of red). */
  protected readonly isMidTyping = computed(() => {
    if (!this.focused() || this.blurred() || this.composed().error === null) {
      return false;
    }
    if (this.qualifier() === 'between') {
      const startOk = this.start().trim() === '' || isPlausibleDatePrefix(this.start()) || composeDate('exact', this.start(), '').readable !== null;
      const endOk = this.end().trim() === '' || isPlausibleDatePrefix(this.end()) || composeDate('exact', this.end(), '').readable !== null;
      return startOk && endOk && this.composed().errorKind !== 'inverted';
    }
    return isPlausibleDatePrefix(this.start());
  });

  protected readonly showError = computed(() => this.composed().error !== null && (this.forceError() || !this.isMidTyping()));

  protected readonly typingHint = computed(() => {
    if (!this.isMidTyping() || this.forceError()) {
      return null;
    }
    if (this.qualifier() === 'between') {
      if (this.start().trim() !== '' && this.end().trim() === '') {
        return 'Add an end date to complete the range.';
      }
      if (this.start().trim() === '' && this.end().trim() !== '') {
        return 'Add a start date to complete the range.';
      }
    }
    return 'Keep typing — e.g. 1916, Dec 1916, or 12 Dec 1916.';
  });

  private lastEmitted: string | null = null;
  private onChange: (value: string) => void = () => {};
  private onTouched: () => void = () => {};

  constructor() {
    effect(() => {
      const incoming = this.value();
      if (incoming !== undefined && incoming !== this.lastEmitted) {
        this.applyExternal(incoming);
      }
    });
  }

  writeValue(value: string | null | undefined): void {
    this.applyExternal(value ?? '');
  }

  /** Reveals any inline error immediately, e.g. when a parent form blocks submission while the input is still focused. */
  revealError(): void {
    this.blurred.set(true);
    this.onTouched();
  }

  registerOnChange(fn: (value: string) => void): void {
    this.onChange = fn;
  }

  registerOnTouched(fn: () => void): void {
    this.onTouched = fn;
  }

  setDisabledState(isDisabled: boolean): void {
    this.disabled.set(isDisabled);
  }

  protected pickQualifier(next: DateQualifier): void {
    this.qualifier.set(next);
    if (next !== 'between') {
      this.end.set('');
    }
    this.blurred.set(false);
    this.emit();
    afterNextRender(
      () => {
        if (next === 'between' && this.start().trim() !== '') {
          this.endInput()?.nativeElement.focus();
        } else {
          this.startInput()?.nativeElement.focus();
        }
      },
      { injector: this.injector },
    );
  }

  protected clear(): void {
    this.qualifier.set('exact');
    this.start.set('');
    this.end.set('');
    this.blurred.set(false);
    this.emit();
    afterNextRender(() => this.startInput()?.nativeElement.focus(), { injector: this.injector });
  }

  protected onFocusIn(): void {
    this.focused.set(true);
  }

  protected onFocusOut(event: FocusEvent): void {
    if (!this.group().nativeElement.contains(event.relatedTarget as Node | null)) {
      this.focused.set(false);
      this.blurred.set(true);
      this.onTouched();
    }
  }

  protected onStartInput(event: Event): void {
    const input = event.target as HTMLInputElement;
    const raw = input.value;
    this.blurred.set(false);
    const shortcut = detectDateShortcut(raw, this.qualifier(), this.end());
    if (shortcut) {
      this.qualifier.set(shortcut.qualifier);
      this.start.set(shortcut.start);
      input.value = shortcut.start;
      if (shortcut.end !== undefined) {
        this.end.set(shortcut.end);
      } else if (shortcut.qualifier !== 'between') {
        this.end.set('');
      }
      this.emit();
      if (shortcut.focusEnd) {
        afterNextRender(() => this.endInput()?.nativeElement.focus(), { injector: this.injector });
      }
      return;
    }

    this.start.set(raw);
    this.emit();
  }

  protected onEndInput(event: Event): void {
    this.blurred.set(false);
    this.end.set((event.target as HTMLInputElement).value);
    this.emit();
  }

  protected onStartKeydown(event: KeyboardEvent): void {
    if (event.key === 'Backspace' && this.start() === '' && this.end() === '' && this.qualifier() !== 'exact') {
      event.preventDefault();
      this.qualifier.set('exact');
      this.emit();
    }
  }

  protected onEndKeydown(event: KeyboardEvent): void {
    if (event.key === 'Backspace' && this.end() === '') {
      event.preventDefault();
      this.startInput()?.nativeElement.focus();
    }
  }

  private applyExternal(raw: string): void {
    this.lastEmitted = raw;
    const parts = decomposeDate(raw);
    this.qualifier.set(parts.qualifier);
    this.start.set(parts.start);
    this.end.set(parts.end);
    this.blurred.set(false);
  }

  private emit(): void {
    const next = this.composed().value;
    this.lastEmitted = next;
    this.onChange(next);
    this.valueChange.emit(next);
  }
}
