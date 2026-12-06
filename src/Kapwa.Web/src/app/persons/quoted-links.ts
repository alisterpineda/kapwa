import { Component, input } from '@angular/core';
import { CitationLinkView } from '../core/models';
import { CitationChip } from './citation-chip';

/** A conclusion's citation links: each one's quoted words first, then its citation chip and its note. */
@Component({
  selector: 'app-quoted-links',
  imports: [CitationChip],
  host: { class: 'block' },
  template: `
    <ul class="citations space-y-1">
      @for (c of links(); track c.citationLinkId) {
        <li [attr.data-link]="c.citationLinkId">
          @if (c.untrusted.quote) {
            <q class="quote">{{ c.untrusted.quote }}</q>{{ ' ' }}
          }
          <app-citation-chip
            [citationId]="c.citationId"
            [linkId]="c.citationLinkId"
            [recordDate]="c.recordDate"
            [locator]="c.locator"
            [sourceTitle]="c.untrusted.sourceTitle"
            [recordEvent]="c.recordEvent"
            [quote]="c.untrusted.quote"
            [backs]="backing()?.get(c.citationId) ?? null"
          />
          @if (c.untrusted.note) {
            {{ ' ' }}<span class="text-muted-foreground">{{ c.untrusted.note }}</span>
          }
        </li>
      }
    </ul>
  `,
})
export class QuotedLinks {
  readonly links = input.required<CitationLinkView[]>();
  /** How many conclusions on the page cite each citation, by citation ID; the chips' cards leave the count out without it. */
  readonly backing = input<ReadonlyMap<string, number> | null>(null);
}
