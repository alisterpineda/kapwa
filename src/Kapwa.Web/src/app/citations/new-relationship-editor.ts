import { Component, computed, input, output } from '@angular/core';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmFieldImports } from '@spartan-ng/helm/field';
import { HlmNativeSelectImports } from '@spartan-ng/helm/native-select';
import { relationshipTypeLabel } from '../core/labels';
import { parentChildTypes } from '../core/vocabulary';
import { FamilyLine, NameRow, Problems, familyKey, namedPeople, rowName } from './citation-form';

/** The boxes of a parent and child written here: the child, up to two parents and the type of the tie. */
@Component({
  selector: 'app-new-relationship-editor',
  imports: [HlmButton, HlmFieldImports, HlmNativeSelectImports],
  host: { class: 'bg-muted/30 grid gap-3 rounded-md p-3 text-sm', 'data-relationship-editor': '' },
  template: `
    <div class="flex items-center justify-between gap-2">
      <span class="font-medium">Parents and child</span>
      <button hlmBtn variant="ghost" size="sm" type="button" aria-label="Remove this relationship" (click)="removed.emit()">Remove</button>
    </div>

    <div class="grid gap-3 sm:grid-cols-3">
      <hlm-field>
        <label hlmFieldLabel [for]="id('child')">Child</label>
        <hlm-native-select data-child [selectId]="id('child')" [value]="'' + line().child" (valueChange)="set({ child: pick($event) })">
          <option hlmNativeSelectOption value="-1"></option>
          @for (row of people(); track row.key) {
            <option hlmNativeSelectOption [value]="'' + row.key">{{ rowName(row) }}</option>
          }
        </hlm-native-select>
      </hlm-field>
      @for (slot of [0, 1]; track slot) {
        <hlm-field>
          <label hlmFieldLabel [for]="id('parent-' + slot)">Parent</label>
          <hlm-native-select data-parent [selectId]="id('parent-' + slot)" [value]="'' + line().parents[slot]" (valueChange)="setParent(slot, $event)">
            <option hlmNativeSelectOption value="-1"></option>
            @for (row of people(); track row.key) {
              <option hlmNativeSelectOption [value]="'' + row.key">{{ rowName(row) }}</option>
            }
          </hlm-native-select>
        </hlm-field>
      }
    </div>

    <hlm-field class="sm:max-w-xs">
      <label hlmFieldLabel [for]="id('type')">Type</label>
      <hlm-native-select
        data-type
        [selectId]="id('type')"
        [disabled]="storedType() !== null"
        [value]="storedType() ?? line().type"
        (valueChange)="set({ type: $event ?? 'birth' })"
      >
        @for (type of types; track type) {
          <option hlmNativeSelectOption [value]="type">{{ typeLabel(type) }}</option>
        }
      </hlm-native-select>
      @if (storedType() !== null) {
        <hlm-field-description>Already in the tree. This citation is added as evidence; nothing is duplicated.</hlm-field-description>
      } @else {
        <hlm-field-description>New</hlm-field-description>
      }
    </hlm-field>

    @if (shown()[familyKey(line())]; as text) {
      <hlm-field-error forceShow>{{ text }}</hlm-field-error>
    }
    <div class="flex justify-end">
      <button hlmBtn variant="outline" size="sm" type="button" (click)="done.emit()">Done</button>
    </div>
  `,
})
export class NewRelationshipEditor {
  readonly line = input.required<FamilyLine>();
  /** The form's name rows, which the line can name once they are linked or new. */
  readonly names = input.required<NameRow[]>();
  /** The type the tree holds the named parents and child under, or null when it does not hold them all. */
  readonly storedType = input.required<string | null>();
  /** The messages to show, keyed as `problems` keys them. */
  readonly shown = input<Problems>({});
  readonly changed = output<FamilyLine>();
  readonly removed = output<void>();
  readonly done = output<void>();

  protected readonly familyKey = familyKey;
  protected readonly rowName = rowName;
  protected readonly typeLabel = relationshipTypeLabel;
  protected readonly types = parentChildTypes;

  /** The rows that can be chosen: every one a line can name, and no removed one unless on this line. */
  protected readonly people = computed(() => {
    const { child, parents } = this.line();
    return namedPeople(this.names()).filter((row) => !row.removed || row.key === child || parents.includes(row.key));
  });

  protected id(box: string): string {
    return `family-${this.line().key}-${box}`;
  }

  protected pick(value: string | null | undefined): number {
    return Number(value ?? -1);
  }

  protected set(patch: Partial<FamilyLine>): void {
    this.changed.emit({ ...this.line(), ...patch });
  }

  protected setParent(slot: number, value: string | null | undefined): void {
    const parents: [number, number] = [this.line().parents[0], this.line().parents[1]];
    parents[slot] = this.pick(value);
    this.set({ parents });
  }
}
