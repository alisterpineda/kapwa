import { Component, input } from '@angular/core';
import { injectBrnCollapsible } from '@spartan-ng/brain/collapsible';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmCollapsibleImports } from '@spartan-ng/helm/collapsible';
import { CitationLinkView } from '../core/models';
import { LinkChips } from './link-chips';
import { Backing, distinctCitations } from './person-lines';

/** What a row's evidence toggle says, "2 citations" or "Notes", or null when there are no citations and no notes to open. */
export function evidenceLabel(links: CitationLinkView[], notes: string | null): string | null {
  const count = distinctCitations(links);
  if (count > 0) {
    return `${count} ${count === 1 ? 'citation' : 'citations'}`;
  }
  return notes ? 'Notes' : null;
}

/** The button on a row's second line that opens and closes its evidence inside an enclosing `hlmCollapsible`. */
@Component({
  selector: 'app-evidence-toggle',
  imports: [HlmButton, HlmCollapsibleImports],
  template: `
    <button
      hlmCollapsibleTrigger
      hlmBtn
      variant="link"
      type="button"
      class="evidence-toggle h-auto p-0 text-xs font-normal text-muted-foreground hover:text-foreground"
    >{{ text() }}</button>
  `,
})
export class EvidenceToggle {
  readonly text = input.required<string>();
}

/** A row's evidence once opened inside an enclosing `hlmCollapsible`: the chips of its citations, then its notes. */
@Component({
  selector: 'app-evidence-panel',
  imports: [HlmCollapsibleImports, LinkChips],
  host: { class: '@container block' },
  template: `
    <hlm-collapsible-content class="block">
      @if (!collapsible || collapsible.expanded()) {
        <div class="evidence mt-1.5 text-xs">
          @if (links().length > 0) {
            <app-link-chips [links]="links()" [backing]="backing()" />
          }
          @if (notes(); as text) {
            <p class="notes mt-1 text-muted-foreground">{{ text }}</p>
          }
        </div>
      }
    </hlm-collapsible-content>
  `,
})
export class EvidencePanel {
  protected readonly collapsible = injectBrnCollapsible();
  readonly links = input.required<CitationLinkView[]>();
  readonly notes = input.required<string | null>();
  readonly backing = input<ReadonlyMap<string, Backing> | null>(null);
}
