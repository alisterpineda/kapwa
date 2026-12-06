import { Component, computed, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideFileText } from '@ng-icons/lucide';
import { HlmHoverCardImports } from '@spartan-ng/helm/hover-card';
import { formatDate } from '../core/dates';
import { CitationLocatorView, DateView } from '../core/models';
import { chipName, chipText, longLocator } from './person-lines';

/**
 * A short link to one citation: "Marriage 1914 · no. 85". It opens the citation, at the citation link when it stands
 * for one, and its accessible name gives the record date, the source title and the locator in words.
 */
@Component({
  selector: 'app-citation-chip',
  imports: [RouterLink, NgIcon, HlmHoverCardImports],
  providers: [provideIcons({ lucideFileText })],
  template: `
    <hlm-hover-card>
      <a
        hlmHoverCardTrigger
        [showDelay]="300"
        [hideDelay]="100"
        [animationDelay]="0"
        class="citation-chip inline-flex items-center gap-1 whitespace-nowrap rounded border border-input px-1.5 text-xs font-medium text-foreground hover:underline"
        [routerLink]="['/citations', citationId()]"
        [fragment]="linkId() ? 'link-' + linkId() : undefined"
        [attr.aria-label]="name()"
        ><ng-icon name="lucideFileText" size="12" aria-hidden="true" />{{ text() }}</a
      >
      <ng-template hlmHoverCardPortal>
        <div hlmHoverCardContent class="citation-card space-y-1">
          @if (sourceTitle()) {
            <p class="font-medium">{{ sourceTitle() }}</p>
          }
          @if (where()) {
            <p class="text-muted-foreground">{{ where() }}</p>
          }
          @if (recorded(); as date) {
            <p class="text-muted-foreground">{{ date }}</p>
          }
          @if (quote()) {
            <q class="quote block">{{ quote() }}</q>
          }
          @if (backsLine(); as line) {
            <p class="backs">{{ line }}</p>
          }
          <a
            class="open-citation text-primary hover:underline"
            [routerLink]="['/citations', citationId()]"
            [fragment]="linkId() ? 'link-' + linkId() : undefined"
            >Open citation</a
          >
        </div>
      </ng-template>
    </hlm-hover-card>
  `,
})
export class CitationChip {
  readonly citationId = input.required<string>();
  readonly linkId = input<string | null>(null);
  readonly recordDate = input<DateView | null | undefined>(null);
  readonly locator = input<CitationLocatorView | null | undefined>(null);
  readonly sourceTitle = input<string | null | undefined>(null);
  readonly recordEvent = input<string | null | undefined>(null);
  /** The words the link quotes from the citation. */
  readonly quote = input<string | null | undefined>(null);
  /** How many conclusions on the page the citation backs, or null where the page has no such count. */
  readonly backs = input<number | null | undefined>(null);

  protected readonly text = computed(() => chipText(this.recordDate(), this.locator(), this.recordEvent()));
  protected readonly name = computed(() => chipName(this.recordDate(), this.sourceTitle(), this.locator(), this.recordEvent()));

  protected readonly where = computed(() => longLocator(this.locator()));
  protected readonly recorded = computed(() => {
    const date = this.recordDate();
    return date ? formatDate(date.normalized) : null;
  });
  protected readonly backsLine = computed(() => {
    const n = this.backs();
    return n == null ? null : `Backs ${n} ${n === 1 ? 'conclusion' : 'conclusions'} on this page`;
  });
}
