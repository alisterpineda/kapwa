import { Component, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { CitationLinkView } from '../core/models';

/** The entries a fact or relationship cites, each linking to its place on the citation page. */
@Component({
  selector: 'app-citation-list',
  imports: [RouterLink],
  template: `
    @if (citations().length > 0) {
      <ul class="citations ml-4 mt-1 space-y-0.5 border-l border-border pl-3 text-sm">
        @for (c of citations(); track c.citationLinkId) {
          <li>
            <a class="hover:underline" [routerLink]="['/trees', treeId(), 'citations', c.citationId]" [fragment]="'link-' + c.citationLinkId">
              {{ c.untrusted.sourceTitle }}
            </a>
            @if (c.untrusted.quote) {
              <i>"{{ c.untrusted.quote }}"</i>
            }
            @if (c.untrusted.note) {
              <span class="text-muted-foreground">{{ c.untrusted.note }}</span>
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
