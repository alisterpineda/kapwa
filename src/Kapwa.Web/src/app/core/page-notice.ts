import { Component, input } from '@angular/core';
import { NgIcon } from '@ng-icons/core';
import { HlmEmptyImports } from '@spartan-ng/helm/empty';

/**
 * A notice that stands where a page's content, or a list in it, would be: an icon, a heading, a line, and, projected,
 * what to do next. Whoever shows it provides the icon it names.
 */
@Component({
  selector: 'app-page-notice',
  imports: [HlmEmptyImports, NgIcon],
  host: { class: 'block' },
  template: `
    <hlm-empty class="border">
      <hlm-empty-header>
        <hlm-empty-media variant="icon"><ng-icon [name]="icon()" /></hlm-empty-media>
        @if (inPage()) {
          <div hlmEmptyTitle>{{ heading() }}</div>
        } @else {
          <h1 hlmEmptyTitle>{{ heading() }}</h1>
        }
        <p hlmEmptyDescription>{{ text() }}</p>
      </hlm-empty-header>
      <hlm-empty-content>
        <ng-content />
      </hlm-empty-content>
    </hlm-empty>
  `,
})
export class PageNotice {
  readonly icon = input.required<string>();
  readonly heading = input.required<string>();
  readonly text = input.required<string>();
  /** Whether the page around it has a heading of its own, so that this one's is not the page's. */
  readonly inPage = input(false);
}
