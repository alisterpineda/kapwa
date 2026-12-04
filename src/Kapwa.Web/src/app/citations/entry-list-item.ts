import { Component, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { entryLocator } from '../core/locator';
import { EntryListItem as Entry } from '../core/models';

/** One entry in a list: its source's title, which leads to the entry, where it is in the source, and the first names it writes. */
@Component({
  selector: 'li[appEntryListItem]',
  imports: [RouterLink],
  host: { class: 'py-1.5' },
  template: `
    @let item = entry();
    <a class="font-medium hover:underline" [routerLink]="['/citations', item.citationId]">{{ item.untrusted.sourceTitle }}</a>
    @if (entryLocator(item); as where) {
      <div class="locator text-muted-foreground text-sm">{{ where }}</div>
    }
    @if (item.untrusted.names.length > 0) {
      <div class="names text-sm">{{ item.untrusted.names.join(', ') }}</div>
    }
  `,
})
export class EntryListItem {
  readonly entry = input.required<Entry>({ alias: 'appEntryListItem' });

  protected readonly entryLocator = entryLocator;
}
