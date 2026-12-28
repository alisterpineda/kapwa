import { Component, input } from '@angular/core';
import { HlmBadge } from '@spartan-ng/helm/badge';
import { PathMark } from './kinship-lines';

/** What there is to know about a link or a couple, a badge each: "Adopted", "Challenged". */
@Component({
  selector: 'app-kin-marks',
  imports: [HlmBadge],
  host: { class: 'contents' },
  template: `
    @for (mark of marks(); track mark.text) {
      <span class="flex max-w-full rounded-4xl bg-background">
        <span hlmBadge variant="outline" class="block max-w-full truncate {{ mark.kind === 'challenged' || mark.kind === 'uncited' ? 'border-warning/30 bg-warning/10 text-warning-foreground' : '' }}" [attr.title]="mark.text">{{ mark.text }}</span>
      </span>
    }
  `,
})
export class KinMarks {
  readonly marks = input.required<PathMark[]>();
}
