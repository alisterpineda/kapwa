import { Component, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { SupportView } from '../core/models';

/** The claims behind a fact or relationship, each linking to its place on the citation page. */
@Component({
  selector: 'app-support-list',
  imports: [RouterLink],
  template: `
    @if (supports().length > 0) {
      <ul class="support">
        @for (s of supports(); track s.supportLinkId) {
          <li>
            <a [routerLink]="['/trees', treeId(), 'citations', s.citationId]" [fragment]="'claim-' + s.claimId">
              {{ s.claimType }} in {{ s.untrusted.sourceTitle }} ({{ s.stance }})
            </a>
            @if (s.stance === 'contradicts') {
              <span class="badge contradicts">contradicts</span>
            }
            @if (s.needsReview) {
              <span class="badge review">needs review</span>
            }
          </li>
        }
      </ul>
    }
  `,
})
export class SupportList {
  readonly treeId = input.required<string>();
  readonly supports = input.required<SupportView[]>();
}
