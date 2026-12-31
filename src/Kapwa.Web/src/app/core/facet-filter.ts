import { Component, computed, input, output } from '@angular/core';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideCirclePlus } from '@ng-icons/lucide';
import { HlmBadge } from '@spartan-ng/helm/badge';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmCheckboxImports } from '@spartan-ng/helm/checkbox';
import { HlmFieldImports } from '@spartan-ng/helm/field';
import { HlmPopoverImports } from '@spartan-ng/helm/popover';
import { HlmSeparator } from '@spartan-ng/helm/separator';

/** One option of a filter, with how many rows would match with it picked; null while the counts are loading. */
export interface FacetOption {
  value: string;
  label: string;
  count: number | null;
}

let nextFacetId = 0;

/**
 * A filter pinned to a list's toolbar: a dashed button that names what it filters and shows what is picked, and a
 * popover of options to tick, any of which a row may match.
 */
@Component({
  selector: 'app-facet-filter',
  imports: [HlmBadge, HlmButton, HlmCheckboxImports, HlmFieldImports, HlmPopoverImports, HlmSeparator, NgIcon],
  providers: [provideIcons({ lucideCirclePlus })],
  template: `
    <hlm-popover align="start" sideOffset="4">
      <button hlmBtn hlmPopoverTrigger variant="outline" size="sm" type="button" class="border-dashed" [attr.aria-label]="buttonLabel()">
        <ng-icon name="lucideCirclePlus" />
        {{ label() }}
        @if (picked().length > 0) {
          <hlm-separator orientation="vertical" class="mx-0.5 h-4 data-vertical:self-center" />
          @if (picked().length > 2) {
            <span hlmBadge variant="secondary" class="rounded-sm px-1 font-normal">{{ picked().length }} selected</span>
          } @else {
            @for (option of pickedOptions(); track option.value) {
              <span hlmBadge variant="secondary" class="rounded-sm px-1 font-normal">{{ option.label }}</span>
            }
          }
        }
      </button>
      <hlm-popover-content class="w-56 p-3" *hlmPopoverPortal="let ctx">
        <ul class="grid gap-2.5" [attr.aria-label]="label()">
          @for (option of options(); track option.value) {
            <li hlmField orientation="horizontal" [class.text-muted-foreground]="option.count === 0 && !isPicked(option.value)">
              <hlm-checkbox [inputId]="id + '-' + option.value" [checked]="isPicked(option.value)" (checkedChange)="toggle(option.value, $event)" />
              <label hlmFieldLabel class="cursor-pointer font-normal" [for]="id + '-' + option.value">
                {{ option.label }}
                {{ ' ' }}<span class="text-muted-foreground ms-auto text-xs tabular-nums">{{ option.count }}</span>
              </label>
            </li>
          }
        </ul>
        @if (picked().length > 0) {
          <hlm-separator />
          <button hlmBtn variant="ghost" size="sm" type="button" class="w-full" (click)="pickedChange.emit([])">Clear {{ label().toLowerCase() }} filter</button>
        }
      </hlm-popover-content>
    </hlm-popover>
  `,
})
export class FacetFilter {
  /** What the filter is on, as its button says it: "Sex", "Type". */
  readonly label = input.required<string>();
  readonly options = input.required<FacetOption[]>();
  readonly picked = input.required<string[]>();
  readonly pickedChange = output<string[]>();

  protected readonly id = `facet-${nextFacetId++}`;
  protected readonly pickedOptions = computed(() => this.options().filter((o) => this.isPicked(o.value)));
  protected readonly buttonLabel = computed(() =>
    this.picked().length === 0 ? `Filter by ${this.label().toLowerCase()}` : `${this.label()}: ${this.pickedOptions().map((o) => o.label).join(', ')}`,
  );

  protected isPicked(value: string): boolean {
    return this.picked().includes(value);
  }

  protected toggle(value: string, on: boolean): void {
    const rest = this.picked().filter((v) => v !== value);
    // Kept in the options' order, so the address does not depend on the order they were ticked.
    const next = on ? this.options().map((o) => o.value).filter((v) => v === value || rest.includes(v)) : rest;
    this.pickedChange.emit(next);
  }
}
