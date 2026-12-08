import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { BrnAccordionContent } from '@spartan-ng/brain/accordion';
import { classes, hlm } from '@spartan-ng/helm/utils';
import type { ClassValue } from 'cn';

@Component({
  selector: 'hlm-accordion-content',
  exportAs: 'hlmAccordionContent',
  changeDetection: ChangeDetectionStrategy.OnPush,
  hostDirectives: [{ directive: BrnAccordionContent, inputs: ['style'] }],
  host: {
    'data-slot': 'accordion-content',
  },
  template: `
    <div [class]="_computedContentClass()">
      <ng-content />
    </div>
  `,
})
export class HlmAccordionContent {
  /** Classes for the wrapper inside, merged over its prose spacing; a form gives its own. */
  public readonly contentClass = input<ClassValue>('');

  protected readonly _computedContentClass = computed(() =>
    hlm(
      'pt-0 pb-4 [&_a]:hover:text-foreground [&_a]:underline [&_a]:underline-offset-3 [&_p:not(:last-child)]:mb-4',
      this.contentClass(),
    ),
  );

  constructor() {
    classes(
      () =>
        'text-sm transition-all data-[state=closed]:h-0 data-[state=open]:h-(--brn-accordion-content-height)',
    );
  }
}
