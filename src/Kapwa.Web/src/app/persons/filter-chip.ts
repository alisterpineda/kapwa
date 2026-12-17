import { Component, computed, input, model, output } from '@angular/core';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideX } from '@ng-icons/lucide';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmButtonGroup } from '@spartan-ng/helm/button-group';
import { HlmCheckboxImports } from '@spartan-ng/helm/checkbox';
import { HlmFieldImports } from '@spartan-ng/helm/field';
import { HlmInput } from '@spartan-ng/helm/input';
import { HlmPopoverImports } from '@spartan-ng/helm/popover';
import { HlmToggleGroupImports } from '@spartan-ng/helm/toggle-group';
import { normalizeText, sameText } from '../core/dates';
import { segmentedToggleItemClass } from '../core/segmented-toggle';
import { FilterKind, PeopleFilter, isFilled, parseFilterYear } from './people-query';

/** What each kind of filter is called on its chip and in Add filter. */
export const filterTitles: Record<FilterKind, string> = {
  surname: 'Surname',
  born: 'Born',
  died: 'Died',
  unsourced: 'Unsourced facts',
  parents: 'Parents',
  citations: 'Citations',
};

/** A filter of each kind as Add filter starts it: one that says nothing yet, or for has and none, has. */
export function newFilter(kind: FilterKind): PeopleFilter {
  switch (kind) {
    case 'surname':
      return { kind, op: 'any', values: [] };
    case 'born':
    case 'died':
      return { kind, op: 'before', from: null, to: null };
    default:
      return { kind, op: 'has' };
  }
}

/** The ways a filter can match, as its toggle names them, and as its chip says them. */
const ops: Record<'surname' | 'year' | 'presence', { value: string; label: string; phrase: string }[]> = {
  surname: [
    { value: 'any', label: 'Is any of', phrase: 'is any of' },
    { value: 'none', label: 'Is none of', phrase: 'is none of' },
  ],
  year: [
    { value: 'between', label: 'Between', phrase: 'between' },
    { value: 'before', label: 'Before', phrase: 'before' },
    { value: 'after', label: 'After', phrase: 'after' },
    { value: 'unknown', label: 'Unknown', phrase: 'is unknown' },
  ],
  presence: [
    { value: 'has', label: 'Has', phrase: 'has' },
    { value: 'none', label: 'Has none', phrase: 'has none' },
  ],
};

const toggleItemClass = `${segmentedToggleItemClass} flex-1 px-1.5 text-xs`;

let nextChipId = 0;

/**
 * A filter added to a list, as a chip that reads as a sentence: "Surname is none of Bautista". The chip opens an editor
 * to change how it matches and what, and its × takes the filter away. A filter not filled in yet says what it needs.
 */
@Component({
  selector: 'li[appFilterChip]',
  imports: [HlmButton, HlmButtonGroup, HlmCheckboxImports, HlmFieldImports, HlmInput, HlmPopoverImports, HlmToggleGroupImports, NgIcon],
  providers: [provideIcons({ lucideX })],
  template: `
    @let f = filter();
    <div
      hlmButtonGroup
      hlmPopover
      align="start"
      sideOffset="4"
      [attachTo]="chipTrigger"
      [state]="open() ? 'open' : 'closed'"
      (stateChanged)="openChange.emit($event === 'open')"
    >
      <button #chipTrigger hlmBtn hlmPopoverTrigger variant="outline" size="sm" type="button" class="gap-1.5 font-normal" [class.bg-accent]="open()">
        <span class="font-medium">{{ title() }}</span>{{ ' ' }}<span class="text-muted-foreground">{{ phrase() }}</span>
        @if (valueText(); as value) {
          {{ ' ' }}<span [class]="isFilled(f) ? 'font-medium' : 'text-muted-foreground italic'">{{ value }}</span>
        }
      </button>
      <button
        hlmBtn
        variant="outline"
        size="icon-sm"
        type="button"
        class="text-muted-foreground"
        [attr.aria-label]="'Remove the ' + title().toLowerCase() + ' filter'"
        (click)="removed.emit()"
      >
        <ng-icon name="lucideX" />
      </button>
      <hlm-popover-content class="w-64 gap-2.5 p-3" *hlmPopoverPortal="let ctx">
        <hlm-toggle-group
          class="bg-muted w-full rounded-lg p-[3px]"
          type="single"
          size="sm"
          [nullable]="false"
          [value]="f.op"
          (valueChange)="setOp($any($event))"
          [attr.aria-label]="title() + ' matches'"
        >
          @for (op of opList(); track op.value) {
            <button hlmToggleGroupItem [class]="toggleItemClass" type="button" [value]="op.value">{{ op.label }}</button>
          }
        </hlm-toggle-group>
        @if (f.kind === 'surname') {
          <input hlmInput class="h-8" type="search" placeholder="Find a surname" aria-label="Find a surname" [value]="find()" (input)="find.set($any($event.target).value)" />
          @if (surnameOptions() === null) {
            <p class="text-muted-foreground text-sm">Loading surnames…</p>
          } @else {
            <ul class="grid max-h-64 gap-2.5 overflow-y-auto" aria-label="Surnames">
              @for (option of shownSurnames(); track option.surname) {
                <li hlmField orientation="horizontal">
                  <hlm-checkbox [inputId]="id + '-' + $index" [checked]="option.picked" (checkedChange)="toggleSurname(option.surname, $event)" />
                  <label hlmFieldLabel class="min-w-0 cursor-pointer font-normal" [for]="id + '-' + $index">
                    <span class="truncate">{{ option.surname }}</span>
                    {{ ' ' }}<span class="text-muted-foreground ms-auto text-xs tabular-nums">{{ option.count }}</span>
                  </label>
                </li>
              } @empty {
                <li class="text-muted-foreground text-sm">No surname matches.</li>
              }
            </ul>
            <p hlmFieldDescription class="text-xs">Surnames recorded as name parts.</p>
          }
        } @else if (f.kind === 'born' || f.kind === 'died') {
          @if (f.op === 'unknown') {
            <p class="text-muted-foreground text-sm">People with no {{ f.kind === 'born' ? 'birth or baptism' : 'death or burial' }} year.</p>
          } @else {
            <div class="flex gap-2">
              @if (f.op === 'between' || f.op === 'after') {
                <hlm-field class="flex-1 gap-1">
                  <label hlmFieldLabel class="text-xs" [for]="id + '-from'">{{ f.op === 'after' ? 'After' : 'From' }}</label>
                  <input hlmInput [id]="id + '-from'" class="h-8" inputmode="numeric" placeholder="Year" [value]="f.from ?? ''" (change)="setYear('from', $any($event.target).value)" />
                </hlm-field>
              }
              @if (f.op === 'between' || f.op === 'before') {
                <hlm-field class="flex-1 gap-1">
                  <label hlmFieldLabel class="text-xs" [for]="id + '-to'">{{ f.op === 'before' ? 'Before' : 'To' }}</label>
                  <input hlmInput [id]="id + '-to'" class="h-8" inputmode="numeric" placeholder="Year" [value]="f.to ?? ''" (change)="setYear('to', $any($event.target).value)" />
                </hlm-field>
              }
            </div>
            <p hlmFieldDescription class="text-xs">
              {{ f.op === 'between' ? 'Both years count. ' : '' }}A {{ f.kind === 'born' ? 'baptism' : 'burial' }} counts when there is no {{ f.kind === 'born' ? 'birth' : 'death' }}.
            </p>
          }
        } @else {
          <p class="text-muted-foreground text-sm">{{ f.op === 'has' ? 'People with at least one.' : 'People with none.' }}</p>
        }
      </hlm-popover-content>
    </div>
  `,
})
export class FilterChip {
  readonly filter = input.required<PeopleFilter>();
  /** The surnames to pick from with their counts, most common first, for a surname filter; null while they load. */
  readonly surnameOptions = input<{ surname: string; count: number }[] | null>(null);
  readonly open = input(false);
  readonly openChange = output<boolean>();
  readonly changed = output<PeopleFilter>();
  readonly removed = output<void>();
  /**
   * What the surname editor's find box holds. The page keeps it, so the surnames offered are narrowed where they come
   * from, and empties it when the editor closes.
   */
  readonly find = model('');

  protected readonly id = `chip-${nextChipId++}`;
  protected readonly toggleItemClass = toggleItemClass;
  protected readonly isFilled = isFilled;

  protected readonly title = computed(() => filterTitles[this.filter().kind]);
  protected readonly opList = computed(() => {
    const kind = this.filter().kind;
    return kind === 'surname' ? ops.surname : kind === 'born' || kind === 'died' ? ops.year : ops.presence;
  });
  protected readonly phrase = computed(() => this.opList().find((o) => o.value === this.filter().op)?.phrase ?? '');

  /** What the chip says after how it matches: the surnames or years, or what it still needs. */
  protected readonly valueText = computed(() => {
    const f = this.filter();
    if (f.kind === 'surname') {
      return f.values.length === 0 ? 'pick some' : f.values.length > 2 ? `${f.values.length} surnames` : f.values.join(', ');
    }
    if (f.kind === 'born' || f.kind === 'died') {
      switch (f.op) {
        case 'before':
          return f.to === null ? 'a year' : String(f.to);
        case 'after':
          return f.from === null ? 'a year' : String(f.from);
        case 'between':
          return f.from === null || f.to === null ? 'two years' : `${f.from}–${f.to}`;
        default:
          return '';
      }
    }
    return '';
  });

  /**
   * The surnames the editor lists: those offered for its find box, the picked ones first among them. A picked surname
   * not offered is listed too while it matches the find box, with no count.
   */
  protected readonly shownSurnames = computed(() => {
    const f = this.filter();
    const picked = f.kind === 'surname' ? f.values : [];
    const offered = this.surnameOptions() ?? [];
    const find = normalizeText(this.find());
    return [
      ...picked
        .filter((p) => !offered.some((o) => sameText(o.surname, p)) && normalizeText(p).includes(find))
        .map((surname) => ({ surname, count: null as number | null })),
      ...offered,
    ]
      .map((o) => ({ ...o, picked: picked.some((p) => sameText(p, o.surname)) }))
      .sort((a, b) => Number(b.picked) - Number(a.picked));
  });

  protected setOp(op: string): void {
    const f = this.filter();
    if (op === f.op) {
      return;
    }
    switch (f.kind) {
      case 'surname':
        this.changed.emit({ ...f, op: op as 'any' | 'none' });
        break;
      case 'born':
      case 'died': {
        // A year typed for one way of matching carries to the next where it fits.
        const year = f.to ?? f.from;
        const next = op as typeof f.op;
        this.changed.emit({
          ...f,
          op: next,
          from: next === 'after' ? year : next === 'between' ? f.from : null,
          to: next === 'before' ? year : next === 'between' ? f.to : null,
        });
        break;
      }
      default:
        this.changed.emit({ ...f, op: op as 'has' | 'none' });
    }
  }

  protected setYear(end: 'from' | 'to', text: string): void {
    const f = this.filter();
    if (f.kind !== 'born' && f.kind !== 'died') {
      return;
    }
    this.changed.emit({ ...f, [end]: parseFilterYear(text) });
  }

  protected toggleSurname(surname: string, on: boolean): void {
    const f = this.filter();
    if (f.kind !== 'surname') {
      return;
    }
    const rest = f.values.filter((v) => !sameText(v, surname));
    this.changed.emit({ ...f, values: on ? [...rest, surname] : rest });
  }
}
