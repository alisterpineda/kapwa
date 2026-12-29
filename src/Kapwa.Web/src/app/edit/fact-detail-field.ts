import { Component, forwardRef, input, linkedSignal, output, signal } from '@angular/core';
import { ControlValueAccessor, NG_VALUE_ACCESSOR } from '@angular/forms';
import { HlmFieldImports } from '@spartan-ng/helm/field';
import { HlmInput } from '@spartan-ng/helm/input';
import { FactDetailBoxDefinition } from '../core/vocabulary';

/**
 * One of a fact's detail boxes, such as a military service's rank: its label, a text box and its hint. Works with both
 * Reactive Forms (`formControlName`) and `[value]`/`(valueChange)`.
 */
@Component({
  selector: 'app-fact-detail-field',
  imports: [HlmFieldImports, HlmInput],
  providers: [{ provide: NG_VALUE_ACCESSOR, useExisting: forwardRef(() => FactDetailField), multi: true }],
  host: { class: 'block' },
  template: `
    <hlm-field>
      <label hlmFieldLabel [for]="inputId()">{{ detail().label }}</label>
      <input
        #box
        hlmInput
        type="text"
        [id]="inputId()"
        [value]="current()"
        [disabled]="disabled()"
        (input)="change(box.value)"
        (blur)="onTouched()"
      />
      @if (detail().hint; as hint) {
        <p hlmFieldDescription>{{ hint }}</p>
      }
    </hlm-field>
  `,
})
export class FactDetailField implements ControlValueAccessor {
  readonly detail = input.required<FactDetailBoxDefinition>();
  /** The text box's ID. */
  readonly inputId = input.required<string>();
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
