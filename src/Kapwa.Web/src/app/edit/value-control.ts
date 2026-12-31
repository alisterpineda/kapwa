import { Directive, input, linkedSignal, output, signal } from '@angular/core';
import { ControlValueAccessor } from '@angular/forms';

/**
 * Shared ControlValueAccessor base for string controls that work with both Reactive Forms (`formControlName`)
 * and standalone `[value]` / `(valueChange)` bindings.
 */
@Directive()
export abstract class TextValueControl implements ControlValueAccessor {
  /** Controlled value when used outside Reactive Forms. */
  readonly value = input<string | null | undefined>(undefined);
  readonly valueChange = output<string>();

  protected readonly current = linkedSignal(() => this.value() ?? '');
  protected readonly disabled = signal(false);

  private onChange: (value: string) => void = () => {};
  protected onTouched: () => void = () => {};

  writeValue(value: string | null | undefined): void {
    this.current.set(value ?? '');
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

  protected change(next: string): void {
    this.current.set(next);
    this.onChange(next);
    this.valueChange.emit(next);
  }
}
