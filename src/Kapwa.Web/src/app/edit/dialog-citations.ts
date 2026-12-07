import { Component, input, linkedSignal, output } from '@angular/core';
import { CitationLinkView } from '../core/models';
import { CitationLinkChange, CitationList } from '../persons/citation-list';

/**
 * The citation links of the record an edit dialog edits, each of which can be removed. The list shows each removal
 * once the server has saved it, and `changed` fires then, so the dialog can stay open.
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
    this.links.update((links) => links.filter((l) => l.citationLinkId !== change.linkId));
    this.changed.emit();
  }
}
