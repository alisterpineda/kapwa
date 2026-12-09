import { Component, input } from '@angular/core';
import { CitationLinkView } from '../core/models';
import { CitationChip } from './citation-chip';

/** A conclusion's citation links, as a row of citation chips. */
@Component({
  selector: 'app-link-chips',
  imports: [CitationChip],
  host: { class: 'block' },
  template: `
    <ul class="citations flex flex-wrap gap-1.5">
      @for (c of links(); track c.citationLinkId) {
        <li class="flex leading-none" [attr.data-link]="c.citationLinkId">
          <app-citation-chip
            [citationId]="c.citationId"
            [linkId]="c.citationLinkId"
            [recordDate]="c.recordDate"
            [locator]="c.locator"
            [sourceTitle]="c.untrusted.sourceTitle"
            [recordEvent]="c.recordEvent"
            [backs]="backing()?.get(c.citationId) ?? null"
          />
        </li>
      }
    </ul>
  `,
})
export class LinkChips {
  readonly links = input.required<CitationLinkView[]>();
  /** How many conclusions on the page cite each citation, by citation ID; the chips' cards leave the count out without it. */
  readonly backing = input<ReadonlyMap<string, number> | null>(null);
}
