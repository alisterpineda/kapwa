import { Component, input } from '@angular/core';
import { CitationLinkView } from '../core/models';
import { RecordChip } from './record-chip';

/** A conclusion's citation links: each one's quoted words first, then its record chip and its note. */
@Component({
  selector: 'app-quoted-links',
  imports: [RecordChip],
  host: { class: 'block' },
  template: `
    <ul class="citations space-y-1">
      @for (c of links(); track c.citationLinkId) {
        <li [attr.data-link]="c.citationLinkId">
          @if (c.untrusted.quote) {
            <q class="quote">{{ c.untrusted.quote }}</q>{{ ' ' }}
          }
          <app-record-chip
            [citationId]="c.citationId"
            [linkId]="c.citationLinkId"
            [recordDate]="c.recordDate"
            [locator]="c.locator"
            [sourceTitle]="c.untrusted.sourceTitle"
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
}
