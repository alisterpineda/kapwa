import { Component, computed, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { ResearchNoteCitationView } from '../core/models';
import { citationName } from './research-lines';

/** A run of a note's text: a marker that has a citation, or plain text. */
interface Piece {
  text: string;
  citation?: ResearchNoteCitationView;
}

/**
 * A research note's text as written, line breaks kept, with each marker such as `[1]` that one of the citations is
 * numbered drawn as a link to it. A marker with no such citation stays plain text.
 */
@Component({
  selector: 'app-research-text',
  imports: [RouterLink],
  host: { class: 'block' },
  // The blocks sit against each other: whitespace between them would show, since the paragraph keeps the text's own.
  template: `<p class="whitespace-pre-line break-words text-sm leading-relaxed">@for (piece of pieces(); track $index) {@if (piece.citation; as citation) {<a class="inline-link" [routerLink]="['/citations', citation.citationId]" [attr.aria-label]="citationName(citation)">{{ piece.text }}</a>} @else {<span>{{ piece.text }}</span>}}</p>`,
})
export class ResearchText {
  readonly text = input.required<string>();
  readonly citations = input.required<ResearchNoteCitationView[]>();

  protected readonly pieces = computed<Piece[]>(() => {
    const numbered = new Map(this.citations().map((c) => [c.number, c]));
    // Splitting on a captured group leaves the plain text at the even places and each marker's digits at the odd ones.
    return this.text()
      .split(/\[(\d+)\]/)
      .map((part, i) => (i % 2 === 0 ? { text: part } : { text: `[${part}]`, citation: numbered.get(Number(part)) }));
  });

  protected readonly citationName = citationName;
}
