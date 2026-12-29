import { Component, computed, input, output } from '@angular/core';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmCheckboxImports } from '@spartan-ng/helm/checkbox';
import { HlmFieldImports } from '@spartan-ng/helm/field';
import { HlmNativeSelectImports } from '@spartan-ng/helm/native-select';
import { label } from '../core/labels';
import { FactBox, FactDetailBox, factBoxes, factDetailBoxes, factPeople, valueLabel } from '../core/vocabulary';
import { DateInput } from '../edit/date-input';
import { FactDetailField } from '../edit/fact-detail-field';
import { FactValueBox } from '../edit/fact-value-box';
import { PlacePicker } from '../edit/place-picker';
import { FactLine, NameRow, Problems, factDateKey, factKey, namedPeople, rowName } from './citation-form';

/**
 * The boxes of a fact written here: what its type takes, and who else it is about. A fact of a pair type asks for the
 * other person; any other type can be given to more people, one fact each. Under a person's row that person is already
 * on it; with no row, everyone is chosen here.
 */
@Component({
  selector: 'app-new-fact-editor',
  imports: [HlmButton, HlmCheckboxImports, HlmFieldImports, HlmNativeSelectImports, DateInput, FactDetailField, FactValueBox, PlacePicker],
  host: { class: 'bg-muted/30 grid gap-3 rounded-md p-3 text-sm', 'data-fact-editor': '' },
  template: `
    <div class="flex items-center justify-between gap-2">
      <span class="font-medium">{{ title() }}</span>
      <button hlmBtn variant="ghost" size="sm" type="button" [attr.aria-label]="'Remove this ' + title().toLowerCase()" (click)="removed.emit()">
        Remove
      </button>
    </div>

    @if (pair()) {
      <div class="grid gap-3 sm:grid-cols-2">
        @for (slot of slots(); track slot) {
          <hlm-field>
            <label hlmFieldLabel [for]="id('who-' + slot)">{{ rowKey() !== null ? 'With' : slot === 0 ? 'First person' : 'Second person' }}</label>
            <hlm-native-select data-with [selectId]="id('who-' + slot)" [value]="'' + line().people[slot]" (valueChange)="setPartner(slot, $event)">
              <option hlmNativeSelectOption value="-1"></option>
              @for (row of others(); track row.key) {
                <option hlmNativeSelectOption [value]="'' + row.key">{{ rowName(row) }}</option>
              }
            </hlm-native-select>
          </hlm-field>
        }
      </div>
    }

    @if (uses('value')) {
      <hlm-field>
        <label hlmFieldLabel [for]="id('value')">{{ valueLabel(line().type) }}</label>
        <app-fact-value-box [inputId]="id('value')" [type]="line().type" [value]="line().value" (valueChange)="set({ value: $event })" />
      </hlm-field>
    }
    @for (detail of detailBoxes; track detail.box) {
      @if (uses(detail.box)) {
        <app-fact-detail-field [detail]="detail" [inputId]="id(detail.box)" [value]="line()[detail.box]" (valueChange)="setDetail(detail.box, $event)" />
      }
    }
    @if (uses('date')) {
      <hlm-field>
        <label hlmFieldLabel [for]="id('date')">Date</label>
        <app-date-input [inputId]="id('date')" [value]="line().date" [forceError]="!!shown()[factDateKey(line())]" (valueChange)="set({ date: $event })" />
      </hlm-field>
    }
    @if (uses('place')) {
      <app-place-picker [value]="line().place" (valueChange)="set({ place: $event })" />
    }

    @if (!pair() && (rowKey() === null || others().length > 0)) {
      <fieldset hlmFieldSet>
        <legend hlmFieldLegend variant="label">{{ rowKey() === null ? 'For' : 'Also for' }}</legend>
        <div class="flex flex-wrap items-center gap-x-4 gap-y-2">
          @for (row of others(); track row.key) {
            <hlm-field orientation="horizontal" class="w-auto">
              <hlm-checkbox [inputId]="id('who-person-' + row.key)" [checked]="line().people.includes(row.key)" (checkedChange)="toggle(row.key)" />
              <label hlmFieldLabel class="font-normal" [for]="id('who-person-' + row.key)">{{ rowName(row) }}</label>
            </hlm-field>
          } @empty {
            <span class="text-muted-foreground">Link a name or add it to the tree to choose it here.</span>
          }
        </div>
      </fieldset>
    }

    @if (shown()[factKey(line())]; as text) {
      <hlm-field-error forceShow>{{ text }}</hlm-field-error>
    }
    <div class="flex justify-end">
      <button hlmBtn variant="outline" size="sm" type="button" (click)="done.emit()">Done</button>
    </div>
  `,
})
export class NewFactEditor {
  readonly line = input.required<FactLine>();
  /** The form's name rows. */
  readonly names = input.required<NameRow[]>();
  /** The key of the name row the boxes are under, or null when no row shows the fact. */
  readonly rowKey = input.required<number | null>();
  /** The messages to show, keyed as `problems` keys them. */
  readonly shown = input<Problems>({});
  readonly changed = output<FactLine>();
  readonly removed = output<void>();
  readonly done = output<void>();

  protected readonly valueLabel = valueLabel;
  protected readonly detailBoxes = factDetailBoxes;
  protected readonly factKey = factKey;
  protected readonly factDateKey = factDateKey;
  protected readonly rowName = rowName;

  protected readonly title = computed(() => label(this.line().type));
  protected readonly pair = computed(() => factPeople(this.line().type) === 'pair');
  /** The rows that can be chosen: every one a fact can be about but the one the boxes are under, and no removed one unless on the fact. */
  protected readonly others = computed(() =>
    namedPeople(this.names()).filter((row) => row.key !== this.rowKey() && (!row.removed || this.line().people.includes(row.key))),
  );
  /** The places of a pair to choose: both, or under a row the one that is not that row's. */
  protected readonly slots = computed(() => {
    const own = this.rowKey();
    return own === null ? [0, 1] : [this.line().people[0] === own ? 1 : 0];
  });

  protected id(box: string): string {
    return `fact-${this.line().key}-${box}`;
  }

  /** Whether the fact's type takes the box. */
  protected uses(box: FactBox): boolean {
    return factBoxes(this.line().type).includes(box);
  }

  protected set(patch: Partial<FactLine>): void {
    this.changed.emit({ ...this.line(), ...patch });
  }

  protected setDetail(box: FactDetailBox, text: string): void {
    const patch: Partial<FactLine> = {};
    patch[box] = text;
    this.set(patch);
  }

  protected toggle(key: number): void {
    const { people } = this.line();
    this.set({ people: people.includes(key) ? people.filter((other) => other !== key) : [...people, key] });
  }

  protected setPartner(slot: number, value: string | null | undefined): void {
    const people = [...this.line().people];
    people[slot] = Number(value ?? -1);
    this.set({ people });
  }
}
