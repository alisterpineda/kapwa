import { Component, computed, forwardRef, input } from '@angular/core';
import { NG_VALUE_ACCESSOR } from '@angular/forms';
import { HlmInput } from '@spartan-ng/helm/input';
import { HlmNativeSelectImports } from '@spartan-ng/helm/native-select';
import { label } from '../core/labels';
import { valueTerms } from '../core/vocabulary';
import { TextValueControl } from './value-control';

/**
 * A fact's value box: a select of the terms the type's value takes, with an empty choice, or a free-text box when the
 * type lists none. Works with both Reactive Forms (`formControlName`) and `[value]`/`(valueChange)`.
 */
@Component({
  selector: 'app-fact-value-box',
  imports: [HlmInput, HlmNativeSelectImports],
  providers: [{ provide: NG_VALUE_ACCESSOR, useExisting: forwardRef(() => FactValueBox), multi: true }],
  host: { class: 'block' },
  template: `
    @if (terms(); as listed) {
      <hlm-native-select [selectId]="inputId()" [value]="current()" [disabled]="disabled()" (valueChange)="change($event ?? '')">
        <option hlmNativeSelectOption value=""></option>
        @for (term of listed; track term) {
          <option hlmNativeSelectOption [value]="term">{{ label(term) }}</option>
        }
      </hlm-native-select>
    } @else {
      <input
        hlmInput
        type="text"
        [id]="inputId()"
        [value]="current()"
        [disabled]="disabled()"
        (input)="change($any($event.target).value)"
        (blur)="onTouched()"
      />
    }
  `,
})
export class FactValueBox extends TextValueControl {
  /** The fact type, whose terms decide between the select and the free-text box. */
  readonly type = input.required<string>();
  /** ID applied to the select or the text box so an external `<label for="...">` binds to it. */
  readonly inputId = input<string>('fact-value');

  protected readonly label = label;
  protected readonly terms = computed(() => valueTerms(this.type()));
}
