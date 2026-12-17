import { Component, input, model } from '@angular/core';
import { HlmFieldImports } from '@spartan-ng/helm/field';
import { HlmToggleGroupImports } from '@spartan-ng/helm/toggle-group';
import { label } from '../core/labels';
import { parentChildStatuses } from '../core/vocabulary';

/**
 * A parent-child relationship's status, which most relationships leave unset: one toggle per status, and pressing the
 * pressed one again unsets it.
 */
@Component({
  selector: 'app-relationship-status-field',
  imports: [HlmFieldImports, HlmToggleGroupImports],
  template: `
    <hlm-field [attr.aria-labelledby]="fieldId() + '-label'">
      <span hlmFieldTitle [id]="fieldId() + '-label'">Status</span>
      <div
        hlmToggleGroup
        type="single"
        variant="outline"
        spacing="2"
        [attr.aria-labelledby]="fieldId() + '-label'"
        [attr.aria-describedby]="fieldId() + '-description'"
        [nullable]="true"
        [value]="value()"
        (valueChange)="choose($event)"
      >
        @for (option of statuses; track option) {
          <button hlmToggleGroupItem type="button" [value]="option">{{ label(option) }}</button>
        }
      </div>
      <p hlmFieldDescription [id]="fieldId() + '-description'">
        Optional. A disproven link stays on record but out of the tree.
      </p>
    </hlm-field>
  `,
})
export class RelationshipStatusField {
  /** The prefix of the field's element IDs, unique on the page. */
  readonly fieldId = input.required<string>();
  /** The chosen status, or null for none. */
  readonly value = model<string | null>(null);

  protected readonly label = label;
  protected readonly statuses = parentChildStatuses;

  protected choose(value: unknown): void {
    this.value.set(typeof value === 'string' ? value : null);
  }
}
