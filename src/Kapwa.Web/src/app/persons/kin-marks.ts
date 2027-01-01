import { Component, input } from '@angular/core';
import { HlmBadge } from '@spartan-ng/helm/badge';
import { PathMark } from './kinship-lines';

/** What there is to know about a link or a couple, a badge each: "Adopted", "Challenged", "Possible match". */
@Component({
  selector: 'app-kin-marks',
  imports: [HlmBadge],
  host: { class: 'contents' },
  template: `
    @for (mark of marks(); track mark.text) {
      <span class="flex max-w-full rounded-4xl bg-background">
        <span hlmBadge variant="outline" class="max-w-full {{ mark.kind === 'challenged' || mark.kind === 'possible' ? 'border-warning/30 bg-warning/10 text-warning-foreground' : '' }}" [attr.title]="mark.text"><span class="truncate">{{ mark.text }}</span></span>
      </span>
    }
  `,
})
export class KinMarks {
  readonly marks = input.required<PathMark[]>();
}
