import { Component, forwardRef, input } from '@angular/core';
import { NG_VALUE_ACCESSOR } from '@angular/forms';
import { HlmFieldImports } from '@spartan-ng/helm/field';
import { HlmInput } from '@spartan-ng/helm/input';
import { FactDetailBoxDefinition } from '../core/vocabulary';
import { TextValueControl } from './value-control';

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
export class FactDetailField extends TextValueControl {
  readonly detail = input.required<FactDetailBoxDefinition>();
  /** The text box's ID. */
  readonly inputId = input.required<string>();
}
