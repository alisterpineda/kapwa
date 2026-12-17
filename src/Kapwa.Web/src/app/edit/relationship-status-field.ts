import { Component, input, model } from '@angular/core';
import { HlmFieldImports } from '@spartan-ng/helm/field';
import { HlmNativeSelectImports } from '@spartan-ng/helm/native-select';
import { label } from '../core/labels';
import { parentChildStatuses } from '../core/vocabulary';

/**
 * A parent-child relationship's status, which most relationships leave unset: a select whose first option, "Not in
 * doubt", is no status. What disproven does is said only once it is chosen.
 */
@Component({
  selector: 'app-relationship-status-field',
  imports: [HlmFieldImports, HlmNativeSelectImports],
  template: `
    <hlm-field>
      <label hlmFieldLabel [for]="fieldId()">Status</label>
      <hlm-native-select [selectId]="fieldId()" [value]="value() ?? ''" (valueChange)="choose($event)">
        <option hlmNativeSelectOption value="">Not in doubt</option>
        @for (option of statuses; track option) {
          <option hlmNativeSelectOption [value]="option">{{ label(option) }}</option>
        }
      </hlm-native-select>
      @if (value() === 'disproven') {
        <p hlmFieldDescription>Stays on record but out of the tree.</p>
      }
    </hlm-field>
  `,
})
export class RelationshipStatusField {
  /** The select's element ID, unique on the page. */
  readonly fieldId = input.required<string>();
  /** The chosen status, or null for none. */
  readonly value = model<string | null>(null);

  protected readonly label = label;
  protected readonly statuses = parentChildStatuses;

  protected choose(value: string | null | undefined): void {
    this.value.set(value ? value : null);
  }
}
