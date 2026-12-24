import { Component, input, output, signal } from '@angular/core';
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

/** The rows of a list whose evidence is open, by a key each row gives. */
export class OpenRows {
  private readonly keys = signal<ReadonlySet<string>>(new Set());

  isOpen(key: string): boolean {
    return this.keys().has(key);
  }

  flip(key: string): void {
    this.keys.update((keys) => {
      const next = new Set(keys);
      if (!next.delete(key)) {
        next.add(key);
      }
      return next;
    });
  }
}

/** The button on a row's second line that opens and closes its evidence. */
@Component({
  selector: 'app-evidence-toggle',
  template: `
    <button type="button" class="evidence-toggle text-xs text-muted-foreground hover:text-foreground hover:underline" [attr.aria-expanded]="open()" (click)="flip.emit()">{{ text() }}</button>
  `,
})
export class EvidenceToggle {
  readonly text = input.required<string>();
  readonly open = input.required<boolean>();
  readonly flip = output<void>();
}

/** A row's evidence once opened: the chips of its citations, then its notes. */
@Component({
  selector: 'app-evidence-panel',
  imports: [LinkChips],
  host: { class: '@container block' },
  template: `
    <div class="evidence mt-1.5 text-xs">
      @if (links().length > 0) {
        <app-link-chips [links]="links()" [backing]="backing()" />
      }
      @if (notes(); as text) {
        <p class="notes mt-1 whitespace-pre-line text-muted-foreground">{{ text }}</p>
      }
    </div>
  `,
})
export class EvidencePanel {
  readonly links = input.required<CitationLinkView[]>();
  readonly notes = input.required<string | null>();
  readonly backing = input<ReadonlyMap<string, Backing> | null>(null);
}
