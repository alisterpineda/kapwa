import { Component, computed, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { CitationLocatorView, DateView } from '../core/models';
import { chipName, chipText } from './person-lines';

/**
 * A short link to one citation: "1914 · f. 153, no. 85". It opens the citation, at the citation link when it stands
 * for one, and its accessible name gives the record date, the source title and the locator in words.
 */
@Component({
  selector: 'app-citation-chip',
  imports: [RouterLink],
  template: `<a
    class="citation-chip inline-block whitespace-nowrap rounded border border-border px-1.5 text-xs text-muted-foreground hover:underline"
    [routerLink]="['/citations', citationId()]"
    [fragment]="linkId() ? 'link-' + linkId() : undefined"
    [attr.aria-label]="name()"
    >{{ text() }}</a
  >`,
})
export class CitationChip {
  readonly citationId = input.required<string>();
  readonly linkId = input<string | null>(null);
  readonly recordDate = input<DateView | null | undefined>(null);
  readonly locator = input<CitationLocatorView | null | undefined>(null);
  readonly sourceTitle = input<string | null | undefined>(null);

  protected readonly text = computed(() => chipText(this.recordDate(), this.locator()));
  protected readonly name = computed(() => chipName(this.recordDate(), this.sourceTitle(), this.locator()));
}
