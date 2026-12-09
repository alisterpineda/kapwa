import { Component, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { citationLocator } from '../core/locator';
import { CitationListItem as Citation } from '../core/models';

/** One citation in a list: its source's title, which leads to the citation, where it is in the source, and the first names it writes. */
@Component({
  selector: 'li[appCitationListItem]',
  imports: [RouterLink],
  host: { class: 'py-1.5' },
  template: `
    @let item = citation();
    <a class="font-medium no-underline hover:underline" [routerLink]="['/citations', item.citationId]">{{ item.untrusted.sourceTitle }}</a>
    @if (citationLocator(item); as where) {
      <div class="locator text-muted-foreground text-sm">{{ where }}</div>
    }
    @if (item.untrusted.names.length > 0) {
      <div class="names text-sm">{{ item.untrusted.names.join(', ') }}</div>
    }
  `,
})
export class CitationListItem {
  readonly citation = input.required<Citation>({ alias: 'appCitationListItem' });

  protected readonly citationLocator = citationLocator;
}
