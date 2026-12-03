import { Component, effect, inject, input, output } from '@angular/core';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmInput } from '@spartan-ng/helm/input';
import { HlmLabel } from '@spartan-ng/helm/label';
import { HlmNativeSelectImports } from '@spartan-ng/helm/native-select';
import { readableDate } from '../core/dates';
import { label } from '../core/labels';
import { FactView, SearchHit } from '../core/models';
import { FactBox, factBoxes, factPeople, factTypes, maritalStatuses, valueLabel } from '../core/vocabulary';
import {
  FactLine,
  NameRow,
  Problems,
  dateFormsMessage,
  emptyFact,
  factKey,
  linkedPersonId,
  namedPeople,
  nextKey,
} from './entry-form';
import { EntryPersons } from './entry-persons';
import { describe } from './fact-words';
import { Typeahead } from './typeahead';

/**
 * The facts the entry states, one line each. A new line opens with the boxes its type uses and asks who it is about:
 * any of the names that are linked or new people, or for a marriage two different ones.
 */
@Component({
  selector: 'app-fact-lines',
  imports: [Typeahead, HlmButton, HlmInput, HlmLabel, HlmNativeSelectImports],
  template: `
    <div class="grid gap-4">
      <div class="flex flex-wrap items-center gap-2">
        <span class="text-sm font-medium">Add a fact:</span>
        @for (type of types; track type) {
          <button hlmBtn variant="outline" size="sm" type="button" (click)="add(type)">
            {{ label(type) }}
          </button>
        }
      </div>

      @for (line of facts(); track line.key) {
        <div class="grid gap-3 border-l-2 pl-3" data-fact-line>
          <div class="flex items-center justify-between gap-2">
            <h3 class="font-medium">{{ label(line.type) }}</h3>
            <button
              hlmBtn
              variant="ghost"
              size="sm"
              type="button"
              [attr.aria-label]="'Remove this ' + label(line.type).toLowerCase()"
              (click)="remove(line)"
            >
              Remove
            </button>
          </div>

          <div class="grid gap-2">
            @if (pair(line)) {
              <div class="grid gap-3 sm:grid-cols-2">
                @for (slot of [0, 1]; track slot) {
                  <div class="grid gap-2">
                    <label hlmLabel [for]="id(line, 'who-' + slot)">{{
                      slot === 0 ? 'First person' : 'Second person'
                    }}</label>
                    <hlm-native-select
                      data-who
                      [selectId]="id(line, 'who-' + slot)"
                      [value]="'' + line.people[slot]"
                      (valueChange)="setSpouse(line, slot, $event)"
                    >
                      <option hlmNativeSelectOption value="-1"></option>
                      @for (row of people(); track row.key) {
                        <option hlmNativeSelectOption [value]="'' + row.key">
                          {{ row.nameAsWritten }}
                        </option>
                      }
                    </hlm-native-select>
                  </div>
                }
              </div>
            } @else {
              <fieldset class="flex flex-wrap items-center gap-x-4 gap-y-1">
                <legend class="text-sm font-medium">Who</legend>
                @for (row of people(); track row.key) {
                  <label class="flex items-center gap-2 text-sm">
                    <input
                      type="checkbox"
                      [checked]="line.people.includes(row.key)"
                      (change)="toggle(line, row.key)"
                    />{{ row.nameAsWritten }}
                  </label>
                } @empty {
                  <span class="text-muted-foreground text-sm"
                    >Link a name or add it to the tree to choose it here.</span
                  >
                }
              </fieldset>
            }
            @if (shown()[factKey(line)]; as text) {
              <p class="text-destructive text-sm" role="alert">{{ text }}</p>
            }
          </div>

          @if (offered(line); as facts) {
            @if (facts.length > 0) {
              <fieldset class="grid gap-1">
                <legend class="text-sm font-medium">Which fact</legend>
                <label class="flex items-center gap-2 text-sm">
                  <input
                    type="radio"
                    [name]="id(line, 'which')"
                    [checked]="line.existingFactId === null"
                    (change)="set(line, { existingFactId: null })"
                  />A new fact
                </label>
                @for (fact of facts; track fact.id) {
                  <label class="flex items-center gap-2 text-sm">
                    <input
                      type="radio"
                      [name]="id(line, 'which')"
                      [checked]="line.existingFactId === fact.id"
                      (change)="set(line, { existingFactId: fact.id })"
                    />Same as: {{ describe(fact) }}
                  </label>
                }
              </fieldset>
            }
          }

          @if (line.existingFactId === null) {
            @if (uses(line, 'value')) {
              <div class="grid gap-2">
                <label hlmLabel [for]="id(line, 'value')">{{ valueLabel(line.type) }}</label>
                @if (line.type === 'marital_status') {
                  <hlm-native-select
                    [selectId]="id(line, 'value')"
                    [value]="line.value"
                    (valueChange)="set(line, { value: $event ?? '' })"
                  >
                    @for (status of statuses; track status) {
                      <option hlmNativeSelectOption [value]="status">{{ label(status) }}</option>
                    }
                  </hlm-native-select>
                } @else {
                  <input
                    hlmInput
                    type="text"
                    [id]="id(line, 'value')"
                    [value]="line.value"
                    (input)="typeInto(line, 'value', $event)"
                  />
                }
              </div>
            }

            @if (uses(line, 'dateAsWritten') || uses(line, 'date')) {
              <div class="grid gap-3 sm:grid-cols-2">
                @if (uses(line, 'dateAsWritten')) {
                  <div class="grid gap-2">
                    <label hlmLabel [for]="id(line, 'date-written')"
                      >Date, in the page's words</label
                    >
                    <input
                      hlmInput
                      type="text"
                      [id]="id(line, 'date-written')"
                      [value]="line.dateAsWritten"
                      (input)="typeInto(line, 'dateAsWritten', $event)"
                    />
                  </div>
                }
                @if (uses(line, 'date')) {
                  <div class="grid gap-2">
                    <label hlmLabel [for]="id(line, 'date')">{{
                      uses(line, 'dateAsWritten') ? 'Date, as you read it' : 'Date'
                    }}</label>
                    <input
                      hlmInput
                      type="text"
                      [id]="id(line, 'date')"
                      [value]="line.date"
                      (input)="typeInto(line, 'date', $event)"
                    />
                    @if (line.date.trim() !== '') {
                      @if (readable(line.date.trim()); as words) {
                        <p class="text-muted-foreground text-sm">Shown as {{ words }}</p>
                      } @else {
                        <p class="text-destructive text-sm" role="alert">{{ dateForms }}</p>
                      }
                    }
                  </div>
                }
              </div>
            }

            @if (uses(line, 'placeAsWritten') || uses(line, 'place')) {
              <div class="grid gap-3 sm:grid-cols-2">
                @if (uses(line, 'placeAsWritten')) {
                  <div class="grid gap-2">
                    <label hlmLabel [for]="id(line, 'place-written')"
                      >Place, in the page's words</label
                    >
                    <input
                      hlmInput
                      type="text"
                      [id]="id(line, 'place-written')"
                      [value]="line.placeAsWritten"
                      (input)="typeInto(line, 'placeAsWritten', $event)"
                    />
                  </div>
                }
                @if (uses(line, 'place')) {
                  <div class="grid gap-2">
                    @if (line.placeId) {
                      <span class="text-sm font-medium">Place</span>
                      <div class="flex items-center gap-2 text-sm">
                        <span>{{ line.placeName }}</span>
                        <button
                          hlmBtn
                          variant="ghost"
                          size="sm"
                          type="button"
                          (click)="set(line, { placeId: null, placeName: '' })"
                        >
                          Clear
                        </button>
                      </div>
                    } @else {
                      <app-typeahead
                        kind="place"
                        label="Place"
                        placeholder="Search places"
                        (picked)="pickPlace(line, $event)"
                      />
                    }
                  </div>
                }
              </div>
            }
          }

          <div class="grid gap-2">
            <label hlmLabel [for]="id(line, 'quote')">Quote</label>
            <input
              hlmInput
              type="text"
              [id]="id(line, 'quote')"
              [value]="line.quote"
              (input)="typeInto(line, 'quote', $event)"
            />
          </div>
        </div>
      }
    </div>
  `,
})
export class FactLines {
  /** The form's fact lines. */
  readonly facts = input.required<FactLine[]>();
  /** The form's name rows, which a fact can be about once they are linked or new. */
  readonly names = input.required<NameRow[]>();
  /** The messages to show, keyed as `problems` keys them. */
  readonly shown = input<Problems>({});
  readonly changed = output<FactLine[]>();

  private readonly persons = inject(EntryPersons);

  protected readonly label = label;
  protected readonly describe = describe;
  protected readonly valueLabel = valueLabel;
  protected readonly factKey = factKey;
  protected readonly dateForms = dateFormsMessage;
  protected readonly types = factTypes;
  protected readonly statuses = maritalStatuses;
  protected readonly readable = readableDate;

  constructor() {
    // Asks for the read of each person a new line is about, so the facts they already have can be offered.
    effect(() => {
      for (const line of this.facts()) {
        const personId = this.personOf(line);
        if (personId !== null) {
          this.persons.read(personId);
        }
      }
    });
  }

  /** The person in the tree a new, non-marriage line is about, when it is about one person who is linked. */
  private personOf(line: FactLine): string | null {
    return this.pair(line) || line.people.length !== 1 ? null : linkedPersonId(this.names(), line.people[0]);
  }

  /** Whether the line's type is about two people together. */
  protected pair(line: FactLine): boolean {
    return factPeople(line.type) === 'pair';
  }

  /** The facts of the line's type the person already has, or null when there is no one person to ask about. */
  protected offered(line: FactLine): FactView[] | null {
    const personId = this.personOf(line);
    const person = personId === null ? null : this.persons.read(personId)();
    return person === null ? null : person.facts.filter((fact) => fact.type === line.type);
  }

  protected people(): NameRow[] {
    return namedPeople(this.names());
  }

  protected id(line: FactLine, box: string): string {
    return `fact-${line.key}-${box}`;
  }

  protected uses(line: FactLine, box: FactBox): boolean {
    return factBoxes(line.type).includes(box);
  }

  protected add(type: string): void {
    this.changed.emit([...this.facts(), emptyFact(nextKey(this.facts()), type)]);
  }

  protected remove(line: FactLine): void {
    this.changed.emit(this.facts().filter((l) => l.key !== line.key));
  }

  protected set(line: FactLine, patch: Partial<FactLine>): void {
    this.changed.emit(this.facts().map((l) => (l.key === line.key ? { ...l, ...patch } : l)));
  }

  protected typeInto(
    line: FactLine,
    box: 'value' | 'dateAsWritten' | 'date' | 'placeAsWritten' | 'quote',
    event: Event,
  ): void {
    this.set(line, { [box]: (event.target as HTMLInputElement).value });
  }

  protected toggle(line: FactLine, key: number): void {
    this.set(line, {
      people: line.people.includes(key)
        ? line.people.filter((k) => k !== key)
        : [...line.people, key],
      existingFactId: null,
    });
  }

  protected setSpouse(line: FactLine, slot: number, value: string | null | undefined): void {
    const people = [...line.people];
    people[slot] = Number(value ?? -1);
    this.set(line, { people });
  }

  protected pickPlace(line: FactLine, hit: SearchHit): void {
    this.set(line, { placeId: hit.id, placeName: hit.untrusted.nameAsWritten ?? '' });
  }
}
