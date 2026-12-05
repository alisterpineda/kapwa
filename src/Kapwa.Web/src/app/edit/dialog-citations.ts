import { Component, input, output } from '@angular/core';
import { CitationLinkView } from '../core/models';
import { CitationList } from '../persons/citation-list';

/**
 * The citation links of the record an edit dialog edits, each of which can be edited or removed. `changed` fires once
 * the server has saved such a change.
 */
@Component({
  selector: 'app-dialog-citations',
  imports: [CitationList],
  template: `
    <section class="citations grid gap-2">
      <h3 class="text-sm font-medium">Citations</h3>
      @if (citations().length > 0) {
        <app-citation-list [citations]="citations()" [editable]="true" (changed)="changed.emit()" />
      } @else {
        <p class="text-muted-foreground text-sm">none yet</p>
      }
    </section>
  `,
})
export class DialogCitations {
  readonly citations = input.required<CitationLinkView[]>();
  readonly changed = output<void>();
}
