import { Component, input } from '@angular/core';
import { HlmBadge } from '@spartan-ng/helm/badge';
import { label, nameTypeLabel } from '../core/labels';
import { NameView } from '../core/models';

/** A name as written with its type, over its parts, each above what it is. Made of spans, so it can stand in a label. */
@Component({
  selector: 'app-name-with-parts',
  imports: [HlmBadge],
  host: { class: 'block' },
  template: `
    <span class="flex flex-wrap items-center gap-1.5 text-sm font-medium leading-snug">
      <span>{{ name().untrusted.nameAsWritten }}</span>
      @if (preferred()) {
        <span hlmBadge variant="secondary" class="font-normal">Preferred</span>
      }
      @if (name().type; as type) {
        <span hlmBadge variant="outline" class="name-type font-normal">{{ nameTypeLabel(type) }}</span>
      }
    </span>
    @if (name().parts.length > 0) {
      <span class="name-parts mt-1 flex flex-wrap gap-x-3 gap-y-1 text-xs">
        @for (part of name().parts; track $index) {
          <span class="name-part inline-flex flex-col">
            <span class="part-value text-foreground">{{ part.untrusted.value }}</span>
            <span class="part-label text-muted-foreground">{{ label(part.type) }}</span>
          </span>
        }
      </span>
    }
  `,
})
export class NameWithParts {
  readonly name = input.required<NameView>();
  /** Whether to mark the name as the person's preferred one. */
  readonly preferred = input(false);

  protected readonly label = label;
  protected readonly nameTypeLabel = nameTypeLabel;
}
