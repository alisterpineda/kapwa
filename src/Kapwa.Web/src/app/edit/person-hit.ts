import { Component, input } from '@angular/core';
import { SearchHit } from '../core/models';
import { hitDetails, relatedName } from '../persons/person-lines';

/** A person a search found, as a row of a list: their name, how it is also written, and what tells them from others of the name. */
@Component({
  selector: 'app-person-hit',
  host: { class: 'grid min-w-0 text-start' },
  template: `
    <span class="hit-name">{{ name(hit()) }}</span>
    @if (hit().untrusted.writtenAs; as writtenAs) {
      <span class="also-written text-muted-foreground text-xs">also written {{ writtenAs }}</span>
    }
    @if (details(hit()); as line) {
      <span class="text-muted-foreground text-xs">{{ line }}</span>
    }
  `,
})
export class PersonHit {
  readonly hit = input.required<SearchHit>();

  protected readonly name = relatedName;
  protected readonly details = hitDetails;
}
