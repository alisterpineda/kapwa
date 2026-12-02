import { Component, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { CitationLinkView } from '../core/models';

/** The entries a fact or relationship cites, each linking to its place on the citation page. */
@Component({
  selector: 'app-citation-list',
  imports: [RouterLink],
  template: `
    @if (citations().length > 0) {
      <ul class="citations">
        @for (c of citations(); track c.citationLinkId) {
          <li>
            <a [routerLink]="['/trees', treeId(), 'citations', c.citationId]" [fragment]="'link-' + c.citationLinkId">
              {{ c.untrusted.sourceTitle }}
            </a>
            @if (c.untrusted.quote) {
              <span>"{{ c.untrusted.quote }}"</span>
            }
            @if (c.untrusted.note) {
              <span class="muted">{{ c.untrusted.note }}</span>
            }
          </li>
        }
      </ul>
    }
  `,
})
export class CitationList {
  readonly treeId = input.required<string>();
  readonly citations = input.required<CitationLinkView[]>();
}
