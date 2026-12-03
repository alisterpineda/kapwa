import { Component, inject, input, output } from '@angular/core';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmInput } from '@spartan-ng/helm/input';
import { HlmLabel } from '@spartan-ng/helm/label';
import { HlmNativeSelectImports } from '@spartan-ng/helm/native-select';
import { relationshipTypeLabel } from '../core/labels';
import { parentChildTypes } from '../core/vocabulary';
import {
  CoupleLine,
  FamilyLine,
  NameRow,
  Problems,
  coupleKey,
  couplePeople,
  emptyCouple,
  emptyFamily,
  familyChild,
  familyKey,
  familyParents,
  linkedPersonId,
  namedPeople,
  nextKey,
} from './entry-form';
import { EntryPersons } from './entry-persons';

/** The family and couple lines the entry states, one line each. */
@Component({
  selector: 'app-family-lines',
  imports: [HlmButton, HlmInput, HlmLabel, HlmNativeSelectImports],
  template: `
    <div class="grid gap-4">
      <div class="flex flex-wrap items-center gap-2">
        <span class="text-sm font-medium">Add:</span>
        <button hlmBtn variant="outline" size="sm" type="button" (click)="addFamily()">Parents of …</button>
        <button hlmBtn variant="outline" size="sm" type="button" (click)="addCouple()">Married couple</button>
      </div>

      @for (line of families(); track line.key) {
        <div class="grid gap-3 border-l-2 pl-3" data-family-line>
          <div class="flex items-center justify-between gap-2">
            <h3 class="font-medium">Parents of …</h3>
            <button hlmBtn variant="ghost" size="sm" type="button" aria-label="Remove this family line" (click)="removeFamily(line)">
              Remove
            </button>
          </div>

          <div class="grid gap-3 sm:grid-cols-3">
            <div class="grid gap-2">
              <label hlmLabel [for]="id('family', line.key, 'child')">Child</label>
              <hlm-native-select
                data-child
                [selectId]="id('family', line.key, 'child')"
                [value]="'' + line.child"
                (valueChange)="setFamily(line, { child: pick($event) })"
              >
                <option hlmNativeSelectOption value="-1"></option>
                @for (row of people(); track row.key) {
                  <option hlmNativeSelectOption [value]="'' + row.key">{{ row.nameAsWritten }}</option>
                }
              </hlm-native-select>
            </div>
            @for (slot of [0, 1]; track slot) {
              <div class="grid gap-2">
                <label hlmLabel [for]="id('family', line.key, 'parent-' + slot)">Parent</label>
                <hlm-native-select
                  data-parent
                  [selectId]="id('family', line.key, 'parent-' + slot)"
                  [value]="'' + line.parents[slot]"
                  (valueChange)="setParent(line, slot, $event)"
                >
                  <option hlmNativeSelectOption value="-1"></option>
                  @for (row of people(); track row.key) {
                    <option hlmNativeSelectOption [value]="'' + row.key">{{ row.nameAsWritten }}</option>
                  }
                </hlm-native-select>
              </div>
            }
          </div>
          @if (shown()[familyKey(line)]; as text) {
            <p class="text-destructive text-sm" role="alert">{{ text }}</p>
          }

          @let stored = storedFamilyType(line);
          <div class="grid gap-2 sm:max-w-xs">
            <label hlmLabel [for]="id('family', line.key, 'type')">Type</label>
            <hlm-native-select
              data-type
              [selectId]="id('family', line.key, 'type')"
              [disabled]="stored !== null"
              [value]="stored ?? line.type"
              (valueChange)="setFamily(line, { type: $event ?? 'birth' })"
            >
              @for (type of types; track type) {
                <option hlmNativeSelectOption [value]="type">{{ typeLabel(type) }}</option>
              }
            </hlm-native-select>
          </div>
          @if (stored !== null) {
            <p class="text-muted-foreground text-sm">Already in the tree. This entry is added as evidence; nothing is duplicated.</p>
          } @else {
            <p class="text-muted-foreground text-sm">New</p>
          }

          <div class="grid gap-2">
            <label hlmLabel [for]="id('family', line.key, 'quote')">Quote</label>
            <input
              hlmInput
              type="text"
              [id]="id('family', line.key, 'quote')"
              [value]="line.quote"
              (input)="setFamily(line, { quote: typed($event) })"
            />
          </div>
        </div>
      }

      @for (line of couples(); track line.key) {
        <div class="grid gap-3 border-l-2 pl-3" data-couple-line>
          <div class="flex items-center justify-between gap-2">
            <h3 class="font-medium">Married couple</h3>
            <button hlmBtn variant="ghost" size="sm" type="button" aria-label="Remove this couple" (click)="removeCouple(line)">
              Remove
            </button>
          </div>

          <div class="grid gap-3 sm:grid-cols-2">
            @for (slot of [0, 1]; track slot) {
              <div class="grid gap-2">
                <label hlmLabel [for]="id('couple', line.key, 'person-' + slot)">{{ slot === 0 ? 'First person' : 'Second person' }}</label>
                <hlm-native-select
                  data-spouse
                  [selectId]="id('couple', line.key, 'person-' + slot)"
                  [value]="'' + line.people[slot]"
                  (valueChange)="setSpouse(line, slot, $event)"
                >
                  <option hlmNativeSelectOption value="-1"></option>
                  @for (row of people(); track row.key) {
                    <option hlmNativeSelectOption [value]="'' + row.key">{{ row.nameAsWritten }}</option>
                  }
                </hlm-native-select>
              </div>
            }
          </div>
          @if (shown()[coupleKey(line)]; as text) {
            <p class="text-destructive text-sm" role="alert">{{ text }}</p>
          }

          @let storedCouple = storedCoupleType(line);
          @if (storedCouple !== null) {
            <p class="text-muted-foreground text-sm">
              Already in the tree as {{ typeLabel(storedCouple).toLowerCase() }}. This entry is added as evidence; nothing is duplicated.
            </p>
          } @else {
            <p class="text-muted-foreground text-sm">New</p>
          }

          <div class="grid gap-2">
            <label hlmLabel [for]="id('couple', line.key, 'quote')">Quote</label>
            <input
              hlmInput
              type="text"
              [id]="id('couple', line.key, 'quote')"
              [value]="line.quote"
              (input)="setCouple(line, { quote: typed($event) })"
            />
          </div>
        </div>
      }
    </div>
  `,
})
export class FamilyLines {
  /** The form's family lines. */
  readonly families = input.required<FamilyLine[]>();
  /** The form's couple lines. */
  readonly couples = input.required<CoupleLine[]>();
  /** The form's name rows, which a line can name once they are linked or new. */
  readonly names = input.required<NameRow[]>();
  /** The messages to show, keyed as `problems` keys them. */
  readonly shown = input<Problems>({});
  readonly familiesChanged = output<FamilyLine[]>();
  readonly couplesChanged = output<CoupleLine[]>();

  private readonly persons = inject(EntryPersons);

  protected readonly familyKey = familyKey;
  protected readonly coupleKey = coupleKey;
  protected readonly typeLabel = relationshipTypeLabel;
  protected readonly types = parentChildTypes;

  protected people(): NameRow[] {
    return namedPeople(this.names());
  }

  protected id(kind: string, key: number, box: string): string {
    return `${kind}-${key}-${box}`;
  }

  protected typed(event: Event): string {
    return (event.target as HTMLInputElement).value;
  }

  protected pick(value: string | null | undefined): number {
    return Number(value ?? -1);
  }

  /** The relationships of this kind the person already has with another, from the person's read. */
  private storedBetween(ownKey: number, otherKey: number, kind: string, role: string): string | null {
    const own = linkedPersonId(this.names(), ownKey);
    const other = linkedPersonId(this.names(), otherKey);
    if (own === null || other === null) {
      return null;
    }
    const person = this.persons.read(own)();
    const found = person?.relationships.find((r) => r.kind === kind && r.role === role && r.otherPerson.personId === other);
    return found ? found.relationshipType : null;
  }

  /** The stored type when every parent the line names is already the child's parent, else null. */
  protected storedFamilyType(line: FamilyLine): string | null {
    const child = familyChild(line, this.names());
    const parents = familyParents(line, this.names());
    if (child === -1 || parents.length === 0) {
      return null;
    }
    const stored = parents.map((parent) => this.storedBetween(child, parent, 'parent_child', 'child'));
    return stored.every((type) => type !== null) ? stored[0] : null;
  }

  /** The stored type when the two people are already a couple, else null. */
  protected storedCoupleType(line: CoupleLine): string | null {
    const [first, second] = couplePeople(line, this.names());
    if (first === -1 || second === -1 || first === second) {
      return null;
    }
    return this.storedBetween(first, second, 'couple', 'spouse');
  }

  protected addFamily(): void {
    this.familiesChanged.emit([...this.families(), emptyFamily(nextKey(this.families()))]);
  }

  protected addCouple(): void {
    this.couplesChanged.emit([...this.couples(), emptyCouple(nextKey(this.couples()))]);
  }

  protected removeFamily(line: FamilyLine): void {
    this.familiesChanged.emit(this.families().filter((l) => l.key !== line.key));
  }

  protected removeCouple(line: CoupleLine): void {
    this.couplesChanged.emit(this.couples().filter((l) => l.key !== line.key));
  }

  protected setFamily(line: FamilyLine, patch: Partial<FamilyLine>): void {
    this.familiesChanged.emit(this.families().map((l) => (l.key === line.key ? { ...l, ...patch } : l)));
  }

  protected setCouple(line: CoupleLine, patch: Partial<CoupleLine>): void {
    this.couplesChanged.emit(this.couples().map((l) => (l.key === line.key ? { ...l, ...patch } : l)));
  }

  protected setParent(line: FamilyLine, slot: number, value: string | null | undefined): void {
    const parents: [number, number] = [line.parents[0], line.parents[1]];
    parents[slot] = this.pick(value);
    this.setFamily(line, { parents });
  }

  protected setSpouse(line: CoupleLine, slot: number, value: string | null | undefined): void {
    const people: [number, number] = [line.people[0], line.people[1]];
    people[slot] = this.pick(value);
    this.setCouple(line, { people });
  }
}
