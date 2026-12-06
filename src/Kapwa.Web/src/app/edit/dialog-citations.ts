import { Component, input, linkedSignal, output } from '@angular/core';
import { CitationLinkView } from '../core/models';
import { CitationLinkChange, CitationList } from '../persons/citation-list';

/**
 * The citation links of the record an edit dialog edits, each of which can be edited or removed. The list shows each
 * change once the server has saved it, and `changed` fires then, so the dialog can stay open.
 */
@Component({
  selector: 'app-dialog-citations',
  imports: [CitationList],
  template: `
    <section class="citations grid gap-2">
      <h3 class="text-sm font-medium">Citations</h3>
      @if (links().length > 0) {
        <app-citation-list [citations]="links()" [editable]="true" (changed)="apply($event)" />
      } @else {
        <p class="text-muted-foreground text-sm">none yet</p>
      }
    </section>
  `,
})
export class DialogCitations {
  readonly citations = input.required<CitationLinkView[]>();
  readonly changed = output<void>();

  /** The links as the server now has them: those given, with each change saved since. */
  protected readonly links = linkedSignal(() => this.citations());

  protected apply(change: CitationLinkChange): void {
    this.links.update((links) =>
      change.removed
        ? links.filter((l) => l.citationLinkId !== change.linkId)
        : links.map((l) =>
            l.citationLinkId === change.linkId ? { ...l, untrusted: { ...l.untrusted, quote: change.quote, note: change.note } } : l,
          ),
    );
    this.changed.emit();
  }
}
