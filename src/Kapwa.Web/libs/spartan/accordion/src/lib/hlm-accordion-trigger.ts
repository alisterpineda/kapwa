import { NgTemplateOutlet } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideChevronDown, lucideChevronUp } from '@ng-icons/lucide';
import { BrnAccordionImports } from '@spartan-ng/brain/accordion';
import { hlm } from '@spartan-ng/helm/utils';
import type { ClassValue } from 'cn';

@Component({
  selector: 'hlm-accordion-trigger',
  exportAs: 'hlmAccordionTrigger',
  imports: [BrnAccordionImports, NgIcon, NgTemplateOutlet],
  providers: [provideIcons({ lucideChevronDown, lucideChevronUp })],
  changeDetection: ChangeDetectionStrategy.OnPush,
  // A heading wraps the trigger, at the level the page's outline needs. The trigger checks for its heading as it is
  // made, so each level writes its own button; the label and the icons are drawn once and shown in it.
  template: `
    <ng-template #label><ng-content /></ng-template>
    <ng-template #icons>
      <ng-icon
        name="lucideChevronDown"
        data-slot="accordion-trigger-icon"
        class="pointer-events-none shrink-0 group-aria-expanded/accordion-trigger:hidden"
      />
      <ng-icon
        name="lucideChevronUp"
        data-slot="accordion-trigger-icon"
        class="pointer-events-none shrink-0 group-aria-expanded/accordion-trigger:inline group-aria-[expanded=false]/accordion-trigger:hidden"
      />
    </ng-template>
    @switch (level()) {
      @case (2) {
        <h2 brnAccordionHeader class="flex">
          <button brnAccordionTrigger data-slot="accordion-trigger" [class]="_computedTriggerClass()">
          <ng-container [ngTemplateOutlet]="label" />
          <ng-container [ngTemplateOutlet]="icons" />
        </button>
        </h2>
      }
      @case (4) {
        <h4 brnAccordionHeader class="flex">
          <button brnAccordionTrigger data-slot="accordion-trigger" [class]="_computedTriggerClass()">
          <ng-container [ngTemplateOutlet]="label" />
          <ng-container [ngTemplateOutlet]="icons" />
        </button>
        </h4>
      }
      @default {
        <h3 brnAccordionHeader class="flex">
          <button brnAccordionTrigger data-slot="accordion-trigger" [class]="_computedTriggerClass()">
          <ng-container [ngTemplateOutlet]="label" />
          <ng-container [ngTemplateOutlet]="icons" />
        </button>
        </h3>
      }
    }
  `,
})
export class HlmAccordionTrigger {
  public readonly triggerClass = input<ClassValue>('');
  /** The level of the heading the trigger sits in. */
  public readonly level = input<2 | 3 | 4>(3);

  protected readonly _computedTriggerClass = computed(() =>
    hlm(
      'focus-visible:ring-ring/50 focus-visible:border-ring focus-visible:after:border-ring **:data-[slot=accordion-trigger-icon]:text-muted-foreground! rounded-md py-4 text-start text-sm font-medium hover:underline focus-visible:ring-3 **:data-[slot=accordion-trigger-icon]:ms-auto **:data-[slot=accordion-trigger-icon]:text-[length:--spacing(4)] group/accordion-trigger relative flex flex-1 items-start justify-between border border-transparent transition-all outline-none aria-disabled:pointer-events-none aria-disabled:opacity-50',
      this.triggerClass(),
    ),
  );
}
