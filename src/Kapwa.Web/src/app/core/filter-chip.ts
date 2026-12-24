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
import { normalizeText, sameText } from './dates';
import { ListFilter, isListFilterFilled, parseFilterYear } from './list-query';
import { segmentedItem, segmentedTrack } from './segmented';

/** One selectable option inside a pick-list filter chip. */
export interface FilterPickOption {
  value: string;
  label: string;
  count: number | null;
}

/** Display copy and matching rules for one filter chip kind. */
export interface FilterChipConfig {
  title: string;
  /** For pick filters: copy for the search box, list and summary. */
  pick?: {
    findPlaceholder: string;
    findAriaLabel?: string;
    listAriaLabel: string;
    loadingText: string;
    emptyText: string;
    pluralUnit: string;
    hintText?: string;
    /** Compare picked values case- and accent-insensitively (e.g. surnames). Default false (exact IDs). */
    caseInsensitive?: boolean;
  };
  /** For year filters: explanatory text inside the popover. */
  year?: {
    unknownText: string;
    rangeNote?: string;
  };
  /** For presence filters: explanatory text for has / has none. */
  presence?: {
    hasText: string;
    noneText: string;
  };
}

/** The ways a filter can match, as its toggle names them, and as its chip says them. */
const ops: Record<'pick' | 'year' | 'presence', { value: string; label: string; phrase: string }[]> = {
  pick: [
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

let nextChipId = 0;

/**
 * A filter added to a list, as a chip that reads as a sentence: "Surname is none of Bautista" or "Source is any of
 * Baptism register". The chip opens an editor to change how it matches and what, and its × takes the filter away.
 */
@Component({
  selector: 'li[appFilterChip]',
  imports: [HlmButton, HlmButtonGroup, HlmCheckboxImports, HlmFieldImports, HlmInput, HlmPopoverImports, HlmToggleGroupImports, NgIcon],
  providers: [provideIcons({ lucideX })],
  template: `
    @let f = filter();
    @let cfg = config();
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
        <span class="font-medium">{{ cfg.title }}</span>{{ ' ' }}<span class="text-muted-foreground">{{ phrase() }}</span>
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
        [attr.aria-label]="'Remove the ' + cfg.title.toLowerCase() + ' filter'"
        (click)="removed.emit()"
      >
        <ng-icon name="lucideX" />
      </button>
      <hlm-popover-content class="w-72 gap-2.5 p-3" *hlmPopoverPortal="let ctx">
        <hlm-toggle-group
          class="w-full"
          [class]="segmentedTrack"
          type="single"
          size="sm"
          spacing="0.5"
          [nullable]="false"
          [value]="f.op"
          (valueChange)="setOp($any($event))"
          [attr.aria-label]="cfg.title + ' matches'"
        >
          @for (op of opList(); track op.value) {
            <button hlmToggleGroupItem class="flex-1" [class]="segmentedItem" type="button" [value]="op.value">{{ op.label }}</button>
          }
        </hlm-toggle-group>
        @if (f.mode === 'pick') {
          <input
            hlmInput
            class="h-8"
            type="search"
            [placeholder]="cfg.pick?.findPlaceholder ?? 'Find…'"
            [attr.aria-label]="cfg.pick?.findAriaLabel ?? cfg.pick?.findPlaceholder ?? 'Find'"
            [value]="find()"
            (input)="find.set($any($event.target).value)"
          />
          @if (options() === null) {
            <p class="text-muted-foreground text-sm">{{ cfg.pick?.loadingText ?? 'Loading…' }}</p>
          } @else {
            <ul class="grid max-h-64 gap-2.5 overflow-y-auto" [attr.aria-label]="cfg.pick?.listAriaLabel ?? cfg.title">
              @for (option of shownOptions(); track option.value) {
                <li hlmField orientation="horizontal" class="min-w-0">
                  <hlm-checkbox [inputId]="id + '-' + $index" [checked]="option.picked" (checkedChange)="togglePick(option.value, $event)" />
                  <label hlmFieldLabel class="min-w-0 flex-1 cursor-pointer font-normal" [for]="id + '-' + $index">
                    <span class="truncate">{{ option.label }}</span>
                    {{ ' ' }}<span class="text-muted-foreground ms-auto shrink-0 text-xs tabular-nums">{{ option.count }}</span>
                  </label>
                </li>
              } @empty {
                <li class="text-muted-foreground text-sm">{{ cfg.pick?.emptyText ?? 'No matches.' }}</li>
              }
            </ul>
            @if (cfg.pick?.hintText; as hint) {
              <p hlmFieldDescription class="text-xs">{{ hint }}</p>
            }
          }
        } @else if (f.mode === 'year') {
          @if (f.op === 'unknown') {
            <p class="text-muted-foreground text-sm">{{ cfg.year?.unknownText ?? 'Records with no year.' }}</p>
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
            @if (f.op === 'between' || cfg.year?.rangeNote) {
              <p hlmFieldDescription class="text-xs">
                {{ f.op === 'between' ? 'Both years count. ' : '' }}{{ cfg.year?.rangeNote ?? '' }}
              </p>
            }
          }
        } @else {
          <p class="text-muted-foreground text-sm">
            {{ f.op === 'has' ? (cfg.presence?.hasText ?? 'Records with at least one.') : (cfg.presence?.noneText ?? 'Records with none.') }}
          </p>
        }
      </hlm-popover-content>
    </div>
  `,
})
export class FilterChip {
  readonly filter = input.required<ListFilter>();
  readonly config = input.required<FilterChipConfig>();
  /** The options to pick from with their counts for a pick filter; null while they load. */
  readonly options = input<FilterPickOption[] | null>(null);
  /** Known labels for picked values when the value is an ID rather than the label itself. */
  readonly labels = input<ReadonlyMap<string, string> | null>(null);
  readonly open = input(false);
  readonly openChange = output<boolean>();
  readonly changed = output<ListFilter>();
  readonly removed = output<void>();
  readonly find = model('');

  protected readonly id = `chip-${nextChipId++}`;
  protected readonly segmentedTrack = segmentedTrack;
  protected readonly segmentedItem = segmentedItem;
  protected readonly isFilled = isListFilterFilled;

  protected readonly opList = computed(() => ops[this.filter().mode]);
  protected readonly phrase = computed(() => this.opList().find((o) => o.value === this.filter().op)?.phrase ?? '');

  protected readonly valueText = computed(() => {
    const f = this.filter();
    const cfg = this.config();
    if (f.mode === 'pick') {
      if (f.values.length === 0) {
        return 'pick some';
      }
      if (f.values.length > 2) {
        return `${f.values.length} ${cfg.pick?.pluralUnit ?? 'selected'}`;
      }
      return f.values.map((v) => this.labelFor(v)).join(', ');
    }
    if (f.mode === 'year') {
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

  protected readonly shownOptions = computed(() => {
    const f = this.filter();
    const picked = f.mode === 'pick' ? f.values : [];
    const offered = this.options() ?? [];
    const find = normalizeText(this.find());
    const match = (a: string, b: string) => (this.config().pick?.caseInsensitive ? sameText(a, b) : a === b);
    return [
      ...picked
        .filter((p) => !offered.some((o) => match(o.value, p)) && normalizeText(this.labelFor(p)).includes(find))
        .map((value) => ({ value, label: this.labelFor(value), count: null as number | null })),
      ...offered,
    ]
      .map((o) => ({ ...o, picked: picked.some((p) => match(p, o.value)) }))
      .sort((a, b) => Number(b.picked) - Number(a.picked));
  });

  private labelFor(value: string): string {
    const known = this.labels()?.get(value);
    if (known) {
      return known;
    }
    const offered = this.options()?.find((o) => o.value === value);
    return offered?.label ?? value;
  }

  protected setOp(op: string): void {
    const f = this.filter();
    if (op === f.op) {
      return;
    }
    switch (f.mode) {
      case 'pick':
        this.changed.emit({ ...f, op: op as 'any' | 'none' });
        break;
      case 'year': {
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
      case 'presence':
        this.changed.emit({ ...f, op: op as 'has' | 'none' });
        break;
    }
  }

  protected setYear(end: 'from' | 'to', text: string): void {
    const f = this.filter();
    if (f.mode !== 'year') {
      return;
    }
    this.changed.emit({ ...f, [end]: parseFilterYear(text) });
  }

  protected togglePick(value: string, on: boolean): void {
    const f = this.filter();
    if (f.mode !== 'pick') {
      return;
    }
    const match = (a: string, b: string) => (this.config().pick?.caseInsensitive ? sameText(a, b) : a === b);
    const rest = f.values.filter((v) => !match(v, value));
    this.changed.emit({ ...f, values: on ? [...rest, value] : rest });
  }
}
