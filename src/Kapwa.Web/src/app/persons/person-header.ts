import { Component, computed, input, output } from '@angular/core';
import { HlmButton } from '@spartan-ng/helm/button';
import { label, livingLabel, sexLabel } from '../core/labels';
import { PersonView } from '../core/models';
import { conclusionsCiting, familySearchUrl, identityParts, lifeLine, citationLine, citationsOf, yearOf } from './person-lines';
import { CitationChip } from './citation-chip';

/** The most citations the strip lists one by one; past this it gives their count and the span of their years. */
const listedCitations = 5;

/**
 * What the page says first about a person: when they lived, if any life date is known, who they were, their sex, living status and external
 * IDs, and the citations their conclusions rest on.
 */
@Component({
  selector: 'app-person-header',
  imports: [CitationChip, HlmButton],
  template: `
    @if (life(); as text) {
      <p class="life-line text-lg">{{ text }}</p>
    }
    @if (identity(); as text) {
      <p class="identity">{{ text }}</p>
    }
    <p class="meta text-sm text-muted-foreground">
      {{ sexLabel(person().sex) }} · {{ livingLabel(person().livingStatus) }}@for (id of person().externalIds; track $index) {{{ ' · ' }}@if (id.system === 'familysearch') {<a class="hover:underline" target="_blank" rel="noopener noreferrer" [href]="familySearchUrl(id.untrusted.value)">FamilySearch {{ id.untrusted.value }}</a>} @else {{{ label(id.system) }} {{ id.untrusted.value }}}}
    </p>
    <div class="evidence-strip text-sm text-muted-foreground">
      @if (citations().length === 0) {
        No citations yet
      } @else {
        <span class="rests-on">Rests on {{ citations().length }} {{ citations().length === 1 ? 'citation' : 'citations' }}</span>
        @if (citations().length <= listedCitations) {
          <ul class="citations">
            @for (citation of citations(); track citation.citationId) {
              <li>
                <app-citation-chip
                  [citationId]="citation.citationId"
                  [linkId]="citation.link.citationLinkId"
                  [recordDate]="citation.recordDate"
                  [locator]="citation.locator"
                  [sourceTitle]="citation.sourceTitle"
                  [recordEvent]="citation.link.recordEvent"
                  [quote]="citation.link.untrusted.quote"
                  [backs]="backing().get(citation.citationId) ?? null"
                />
                {{ citationLine(citation.recordDate?.normalized, citation.sourceTitle) }}
              </li>
            }
          </ul>
        } @else if (yearSpan(); as span) {
          <span class="citation-years">{{ ' ' + span }}</span>
        }
        <span class="cited">{{ ' · ' + citedLine() }}</span>
        @if (citations().length > listedCitations) {
          {{ ' ' }}<button hlmBtn type="button" variant="link" size="sm" class="h-auto p-0" (click)="openCitations.emit()">Open Citations</button>
        }
      }
    </div>
  `,
})
export class PersonHeader {
  readonly person = input.required<PersonView>();
  /** The strip asks for the person's conclusions by citation, when it has too many citations to list. */
  readonly openCitations = output<void>();

  protected readonly listedCitations = listedCitations;
  protected readonly sexLabel = sexLabel;
  protected readonly livingLabel = livingLabel;
  protected readonly label = label;
  protected readonly familySearchUrl = familySearchUrl;

  protected readonly life = computed(() => lifeLine(this.person()));
  /** Who the person was, its first letter in upper case: it may open the header when no life dates are known. */
  protected readonly identity = computed(() => {
    const text = identityParts(this.person()).join(' · ');
    return text.charAt(0).toUpperCase() + text.slice(1);
  });
  protected readonly backing = computed(() => conclusionsCiting(this.person()));
  protected readonly citations = computed(() => citationsOf(this.person()));

  /** "<first year>–<last year>" of the dated citations, one year when they share it, or null when none is dated. */
  protected readonly yearSpan = computed(() => {
    const years = this.citations()
      .flatMap((r) => (r.recordDate ? [yearOf(r.recordDate)] : []));
    if (years.length === 0) {
      return null;
    }
    const first = years[0];
    const last = years[years.length - 1];
    return first === last ? first : `${first}–${last}`;
  });

  /** How many of the person's facts and relationships cite nothing. */
  protected readonly citedLine = computed(() => {
    const conclusions = [...this.person().facts, ...this.person().relationships];
    const uncited = conclusions.filter((c) => c.citations.length === 0).length;
    const noun = conclusions.length === 1 ? 'conclusion' : 'conclusions';
    return uncited === 0 ? `all ${conclusions.length} ${noun} cited` : `${uncited} of ${conclusions.length} ${noun} uncited`;
  });

  protected readonly citationLine = citationLine;
}
