import { Component, ElementRef, Injector, computed, effect, inject, input, output, signal } from '@angular/core';
import { NgTemplateOutlet } from '@angular/common';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucidePencil, lucidePlus } from '@ng-icons/lucide';
import { BrnDialogState } from '@spartan-ng/brain/dialog';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmCommandImports } from '@spartan-ng/helm/command';
import { HlmDropdownMenuImports } from '@spartan-ng/helm/dropdown-menu';
import { HlmFieldImports } from '@spartan-ng/helm/field';
import { HlmInput } from '@spartan-ng/helm/input';
import { HlmNativeSelectImports } from '@spartan-ng/helm/native-select';
import { HlmPopoverImports } from '@spartan-ng/helm/popover';
import { readableDate } from '../core/dates';
import { DateInput } from '../edit/date-input';
import { RowMenu } from '../edit/row-menu';
import { placeName } from '../edit/place-choice';
import { PlacePicker } from '../edit/place-picker';
import { label } from '../core/labels';
import { FactView } from '../core/models';
import { SessionService } from '../core/session.service';
import { FactBox, factBoxes, factPeople, factTypes, valueLabel } from '../core/vocabulary';
import {
  FactLine,
  NameRow,
  RemovalChange,
  Problems,
  emptyFact,
  factChanged,
  factDateKey,
  citedNames,
  factGroups,
  factKey,
  isStored,
  linkedPersonId,
  namedPeople,
  nextKey,
} from './citation-form';
import { CitationPersons } from './citation-persons';
import { focusNewLine } from './focus-new-line';
import { RemovalAnswer, RemovalPrompt } from './removal-prompt';
import { RemovedMarker } from './removed-marker';
import { describe } from './fact-words';
import { HlmCheckboxImports } from '@spartan-ng/helm/checkbox';
import { HlmRadioGroupImports } from '@spartan-ng/helm/radio-group';

/** Whether a fact line holds something in the box. */
function holds(line: FactLine, box: FactBox): boolean {
  return box === 'place' ? line.place !== null : line[box].trim() !== '';
}

/**
 * The facts the citation states, one line each. A new line opens with the boxes its type uses and asks who it is about:
 * any of the names that are linked or new people, or for a marriage two different ones.
 */
@Component({
  selector: 'app-fact-lines',
  imports: [HlmRadioGroupImports, HlmCheckboxImports, NgTemplateOutlet, DateInput, RemovalPrompt, RemovedMarker, RowMenu, PlacePicker, NgIcon, HlmButton, HlmCommandImports, HlmDropdownMenuImports, HlmFieldImports, HlmInput, HlmNativeSelectImports, HlmPopoverImports],
  providers: [provideIcons({ lucidePencil, lucidePlus })],
  template: `
    <div class="grid gap-4">
      <!-- One button for every type of fact; its list narrows as the type is typed. -->
      @if (session.canEdit()) {
      <div>
        <hlm-popover align="start" sideOffset="4" [state]="adding()" (stateChanged)="adding.set($event)">
          <button hlmBtn hlmPopoverTrigger variant="outline" size="sm" type="button" data-add-fact>
            <ng-icon name="lucidePlus" />
            Add fact
          </button>
          <hlm-popover-content class="w-56 p-0" *hlmPopoverPortal="let ctx">
            <hlm-command>
              <hlm-command-input placeholder="Type of fact" />
              <hlm-command-list aria-label="Types of fact" class="p-1">
                @for (type of types; track type) {
                  <button hlmCommandItem data-fact-type [value]="label(type)" (selected)="pickType(type)">{{ label(type) }}</button>
                }
                <div *hlmCommandEmptyState hlmCommandEmpty>No such type of fact.</div>
              </hlm-command-list>
            </hlm-command>
          </hlm-popover-content>
        </hlm-popover>
      </div>
      }

      @for (line of newLines(); track line.key) {
        <ng-container [ngTemplateOutlet]="lineTemplate" [ngTemplateOutletContext]="{ $implicit: line }" />
      }
      <!-- Two groups can share a heading, for two people of one name; a line is in one group only. -->
      @for (group of groups(); track group.lines[0].key) {
        <section class="space-y-1.5">
          <h3 class="text-muted-foreground text-xs font-medium">{{ group.heading }}</h3>
          <div class="divide-y divide-border/70">
            @for (line of group.lines; track line.key) {
              <ng-container [ngTemplateOutlet]="lineTemplate" [ngTemplateOutletContext]="{ $implicit: line }" />
            }
          </div>
        </section>
      }
    </div>
    <ng-template #lineTemplate let-line>
        @if (line.deleted !== null) {
          <div class="flex items-center justify-between gap-2 py-2" data-fact-line [attr.id]="linkId(line)">
            <p class="text-muted-foreground text-sm" [class.line-through]="line.removal !== null">Cites a deleted {{ line.deleted }}.</p>
            @if (line.removal !== null) {
              <app-removed-marker (undo)="requestRemoval(line, 'undo')" />
            } @else if (session.canEdit()) {
              <button hlmBtn variant="ghost" size="sm" type="button" (click)="requestRemoval(line, 'mark')">Remove</button>
            }
          </div>
        } @else {
        <div
          class="grid gap-3 py-2"
          [class]="!stored(line) || (isOpen(line) && line.removal === null) ? 'bg-muted/30 my-1 rounded-md p-3' : ''"
          data-fact-line
          [attr.data-new]="stored(line) ? null : ''"
          [attr.id]="linkId(line)"
        >
          <div class="flex items-center justify-between gap-2">
            <div class="flex min-w-0 flex-wrap items-baseline gap-x-2 gap-y-0.5">
              <span class="text-sm font-medium">{{ label(line.type) }}</span>
              @if (!stored(line)) {
                <span class="text-muted-foreground text-xs">New · not saved yet</span>
              } @else if (isChanged(line)) {
                <span class="text-muted-foreground text-xs">Changed · not saved yet</span>
              }
              @if (stored(line) && (!isOpen(line) || line.removal !== null)) {
                <span class="text-muted-foreground text-xs" data-summary [class.line-through]="line.removal !== null">{{ summary(line) }}</span>
              }
            </div>
            @if (stored(line) && line.removal !== null) {
              <app-removed-marker (undo)="requestRemoval(line, 'undo')" />
            } @else if (stored(line) && session.canEdit()) {
              <div class="flex shrink-0 items-center gap-1">
                @if (isOpen(line)) {
                  <button hlmBtn variant="ghost" size="sm" type="button" aria-expanded="true" (click)="toggleOpen(line)">Close</button>
                } @else {
                  <button
                    hlmBtn
                    variant="ghost"
                    size="icon-sm"
                    type="button"
                    aria-expanded="false"
                    [attr.aria-label]="'Edit ' + label(line.type) + aboutNames(line)"
                    (click)="toggleOpen(line)"
                  >
                    <ng-icon name="lucidePencil" />
                  </button>
                }
                <app-row-menu [label]="'Actions for ' + label(line.type) + aboutNames(line)" [menu]="rowMenu" [data]="{ $implicit: line }" />
              </div>
            } @else if (!stored(line)) {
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
            }
          </div>

          @if (stored(line) && (!isOpen(line) || line.removal !== null)) {
            @if (line.removal === null && shown()[factDateKey(line)]; as text) {
              <hlm-field-error forceShow>{{ text }}</hlm-field-error>
            }
          }
          @if (line.removal === 'asking') {
            <app-removal-prompt text="This citation is the only evidence for this fact." (answered)="answer(line, $event)" />
          }

          @if (stored(line)) {
            @if (isOpen(line) && line.removal === null) {
              <p class="text-sm"><span class="font-medium">Who</span> {{ citedNames(line).join(', ') }}</p>
            }
          } @else {
          <div class="grid gap-2">
            @if (pair(line)) {
              <div class="grid gap-3 sm:grid-cols-2">
                @for (slot of [0, 1]; track slot) {
                  <hlm-field>
                    <label hlmFieldLabel [for]="id(line, 'who-' + slot)">{{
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
                  </hlm-field>
                }
              </div>
            } @else {
              <fieldset class="flex flex-wrap items-center gap-x-4 gap-y-1">
                <legend hlmFieldLegend variant="label">Who</legend>
                @for (row of people(); track row.key) {
                  <hlm-field orientation="horizontal" class="w-auto">
                    <hlm-checkbox
                      [inputId]="id(line, 'who-person-' + row.key)"
                      [checked]="line.people.includes(row.key)"
                      (checkedChange)="toggle(line, row.key)"
                    />
                    <label hlmFieldLabel class="font-normal" [for]="id(line, 'who-person-' + row.key)">{{ row.nameAsWritten }}</label>
                  </hlm-field>
                } @empty {
                  <span class="text-muted-foreground text-sm"
                    >Link a name or add it to the tree to choose it here.</span
                  >
                }
              </fieldset>
            }
            @if (shown()[factKey(line)]; as text) {
              <hlm-field-error forceShow>{{ text }}</hlm-field-error>
            }
          </div>
          }

          @if (offered(line); as facts) {
            @if (facts.length > 0) {
              <fieldset hlmFieldSet>
                <legend hlmFieldLegend variant="label">Which fact</legend>
                <hlm-radio-group
                  [name]="id(line, 'which')"
                  [value]="line.existingFactId ?? ''"
                  (valueChange)="set(line, { existingFactId: $any($event) || null })"
                >
                  <hlm-field orientation="horizontal">
                    <hlm-radio value="" [inputId]="id(line, 'which-new')"><hlm-radio-indicator indicator /></hlm-radio>
                    <label hlmFieldLabel class="font-normal" [for]="id(line, 'which-new')">A new fact</label>
                  </hlm-field>
                  @for (fact of facts; track fact.id) {
                    <hlm-field orientation="horizontal">
                      <hlm-radio [value]="fact.id" [inputId]="id(line, 'which-' + fact.id)"><hlm-radio-indicator indicator /></hlm-radio>
                      <label hlmFieldLabel class="font-normal" [for]="id(line, 'which-' + fact.id)">Same as: {{ describe(fact) }}</label>
                    </hlm-field>
                  }
                </hlm-radio-group>
              </fieldset>
            }
          }

          @if (line.existingFactId === null && (!stored(line) || (isOpen(line) && line.removal === null))) {
            @if (uses(line, 'value')) {
              <hlm-field>
                <label hlmFieldLabel [for]="id(line, 'value')">{{ valueLabel(line.type) }}</label>
                <input
                  hlmInput
                  type="text"
                  [id]="id(line, 'value')"
                  [value]="line.value"
                  (input)="typeInto(line, 'value', $event)"
                />
              </hlm-field>
            }

            @if (uses(line, 'date') || uses(line, 'place')) {
              <div class="grid gap-3">
                @if (uses(line, 'date')) {
                  <hlm-field>
                    <label hlmFieldLabel [for]="id(line, 'date')">Date</label>
                    <app-date-input
                      [inputId]="id(line, 'date')"
                      [value]="line.date"
                      [forceError]="!!shown()[factDateKey(line)]"
                      (valueChange)="set(line, { date: $event })"
                    />
                  </hlm-field>
                }
                @if (uses(line, 'place')) {
                  <app-place-picker [value]="line.place" (valueChange)="set(line, { place: $event })" />
                }
              </div>
            }
          }
        </div>
        }
    </ng-template>
    <ng-template #rowMenu let-line>
      <hlm-dropdown-menu class="min-w-40">
        <button hlmDropdownMenuItem type="button" variant="destructive" (triggered)="requestRemoval(line, 'mark')">Remove</button>
      </hlm-dropdown-menu>
    </ng-template>
  `,
})
export class FactLines {
  protected readonly session = inject(SessionService);
  /** The form's fact lines. */
  readonly facts = input.required<FactLine[]>();
  /** The form's name rows, which a fact can be about once they are linked or new. */
  readonly names = input.required<NameRow[]>();
  /** The messages to show, keyed as `problems` keys them. */
  readonly shown = input<Problems>({});
  /** The fact lines as loaded, which a stored line is compared with to be marked changed. */
  readonly loaded = input<FactLine[]>([]);
  readonly changed = output<FactLine[]>();
  /** The user removing a stored line, answering what to do with what only this citation supports, or bringing a line back. */
  readonly removal = output<RemovalChange>();

  private readonly persons = inject(CitationPersons);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly injector = inject(Injector);

  protected readonly label = label;
  protected readonly describe = describe;
  protected readonly valueLabel = valueLabel;
  protected readonly factKey = factKey;
  protected readonly factDateKey = factDateKey;
  protected readonly types = factTypes;
  /** The stored lines the user has opened to edit, by key. */
  protected readonly open = signal<ReadonlySet<number>>(new Set());
  /** Whether the list of fact types is open. */
  protected readonly adding = signal<BrnDialogState>('closed');

  /** The lines written in this form, the last added first, which are drawn right under the buttons that add them. */
  protected readonly newLines = computed(() => this.facts().filter((line) => !isStored(line)).reverse());
  protected readonly citedNames = citedNames;
  /** The stored lines, under the names of the people they are about. */
  protected readonly groups = computed(() => factGroups(this.facts(), this.names()));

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

  /**
   * The person's facts of the line's type that the citation does not cite yet, since a citation cites a fact once, or null
   * when there is no one person to ask about.
   */
  protected offered(line: FactLine): FactView[] | null {
    const personId = this.personOf(line);
    const person = personId === null ? null : this.persons.read(personId)();
    if (person === null) {
      return null;
    }
    const cited = new Set(
      this.facts()
        .filter((other) => other.key !== line.key && other.removal === null)
        .map((other) => (isStored(other) ? other.targetId : other.existingFactId))
        .filter((id): id is string => id !== null),
    );
    return person.facts.filter((fact) => fact.type === line.type && !cited.has(fact.id));
  }

  protected people(): NameRow[] {
    return namedPeople(this.names());
  }

  protected id(line: FactLine, box: string): string {
    return `fact-${line.key}-${box}`;
  }

  /** Whether the line shows the box: its type uses it, or, for a stored line, it holds something. */
  protected uses(line: FactLine, box: FactBox): boolean {
    return factBoxes(line.type).includes(box) || (isStored(line) && holds(line, box));
  }

  protected readonly stored = isStored;

  protected isChanged(line: FactLine): boolean {
    return isStored(line) && line.removal === null && factChanged(line, this.loaded());
  }

  /** " of Antonio Alagon and Aleja Ramasola", or nothing when the line has no one, to end what a button is called. */
  protected aboutNames(line: FactLine): string {
    return line.citedPersons.length === 0 ? '' : ` of ${citedNames(line).join(' and ')}`;
  }

  protected requestRemoval(line: FactLine, action: RemovalChange['action']): void {
    this.removal.emit({ linkIds: line.citationLinkId === null ? [] : [line.citationLinkId], action });
  }

  protected answer(line: FactLine, answer: RemovalAnswer): void {
    this.requestRemoval(line, answer === 'cancel' ? 'undo' : answer);
  }

  protected linkId(line: FactLine): string | null {
    return line.citationLinkId === null ? null : `link-${line.citationLinkId}`;
  }

  protected isOpen(line: FactLine): boolean {
    return this.open().has(line.key);
  }

  protected toggleOpen(line: FactLine): void {
    this.open.update((keys) => {
      return new Set(keys.has(line.key) ? [...keys].filter((key) => key !== line.key) : [...keys, line.key]);
    });
  }

  /**
   * What a stored line says, in a line: its value, date in words and place. Its people are left out, since the heading
   * the line sits under names them.
   */
  protected summary(line: FactLine): string {
    const date = line.date.trim() !== '' ? (readableDate(line.date.trim()) ?? line.date) : '';
    const parts = [line.value, date, line.place ? placeName(line.place) : ''];
    return parts.filter((part) => part.trim() !== '').join(' · ');
  }

  /** Adds a line of the type chosen from the list, and closes the list. */
  protected pickType(type: string): void {
    this.adding.set('closed');
    this.add(type);
  }

  protected add(type: string): void {
    this.changed.emit([...this.facts(), emptyFact(nextKey(this.facts()), type)]);
    // The new line is drawn first among the new ones; once it is, it is scrolled to and takes the cursor.
    focusNewLine(this.host, this.injector, '[data-fact-line][data-new]', 'input, select, textarea');
  }

  protected remove(line: FactLine): void {
    this.changed.emit(this.facts().filter((l) => l.key !== line.key));
  }

  protected set(line: FactLine, patch: Partial<FactLine>): void {
    this.changed.emit(this.facts().map((l) => (l.key === line.key ? { ...l, ...patch } : l)));
  }

  protected typeInto(line: FactLine, box: 'value' | 'date', event: Event): void {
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

}
