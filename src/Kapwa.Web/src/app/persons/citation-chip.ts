import { Component, computed, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideFileText } from '@ng-icons/lucide';
import { HlmBadge } from '@spartan-ng/helm/badge';
import { HlmHoverCardImports } from '@spartan-ng/helm/hover-card';
import { formatDate } from '../core/dates';
import { CitationLocatorView, DateView } from '../core/models';
import { Backing, chipName, chipParts, longLocator } from './person-lines';

/** The longest source title, in characters, that a chip never shortens: about what is left of a longer one at its narrowest. */
const shortTitle = 8;

/**
 * A short link to one citation: "1914 · Libro de casamientos · no. 85". It opens the citation, at the citation link when
 * it stands for one, and its accessible name is those words, then the record date in words. It takes two lines, the where
 * on the second, and one where the nearest `@container` around it is wide.
 */
@Component({
  selector: 'app-citation-chip',
  imports: [RouterLink, NgIcon, HlmBadge, HlmHoverCardImports],
  providers: [provideIcons({ lucideFileText })],
  // The chip is never wider than the row it sits in: long words are cut off with an ellipsis, and the citation shows them whole.
  host: { class: 'flex max-w-full min-w-0' },
  template: `
    <hlm-hover-card class="flex max-w-full min-w-0">
      <a
        hlmBadge
        variant="secondary"
        hlmHoverCardTrigger
        [showDelay]="300"
        [hideDelay]="100"
        [animationDelay]="0"
        class="citation-chip h-auto max-w-full min-w-0 shrink items-start rounded-lg @sm:h-5 @sm:items-center @sm:rounded-4xl bg-secondary/80 text-muted-foreground font-normal no-underline [a]:hover:bg-accent [a]:hover:text-foreground"
        [routerLink]="['/citations', citationId()]"
        [fragment]="linkId() ? 'link-' + linkId() : undefined"
        [attr.aria-label]="name()"
        ><ng-icon
          name="lucideFileText"
          data-icon="inline-start"
          class="mt-0.5 shrink-0 text-muted-foreground transition-colors group-hover/badge:text-foreground @sm:mt-0"
          aria-hidden="true"
        /><span class="flex min-w-0 flex-col @sm:flex-row"
          >@if (lead(); as lead) {<span class="flex min-w-0 @sm:contents"
            >@if (lead.year) {<span class="chip-year shrink-0 whitespace-pre">{{ lead.year }}</span>}@if (lead.title) {<span
              class="chip-title truncate"
              [class]="lead.short ? 'shrink-0' : 'min-w-12 shrink-[999999]'"
              >{{ lead.title }}</span
            >}</span
          >}@if (parts().where; as where) {@if (lead()) {<span class="sr-only @sm:not-sr-only @sm:shrink-0 @sm:whitespace-pre">{{ ' · ' }}</span>}<span class="chip-where truncate">{{ where }}</span>}</span
        ></a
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
          @if (backsLine(); as line) {
            <p class="backs">{{ line }}</p>
          }
          <a
            class="open-citation inline-link"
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
  /** How many facts and relationships on the page the citation backs, or null where the page has no such count. */
  readonly backs = input<Backing | null | undefined>(null);

  protected readonly parts = computed(() => chipParts(this.recordDate(), this.sourceTitle(), this.locator()));
  /**
   * The words before the where, or null when there are none. A short title stays whole; a longer one gives way before the
   * where, by a shrink so large that the where's share of it is no part of a pixel, which would draw its ellipsis.
   */
  protected readonly lead = computed(() => {
    const { year, title } = this.parts();
    return year || title ? { year: year && title ? `${year} · ` : year, title, short: (title?.length ?? 0) <= shortTitle } : null;
  });
  protected readonly name = computed(() => chipName(this.recordDate(), this.sourceTitle(), this.locator()));

  protected readonly where = computed(() => longLocator(this.locator()));
  protected readonly recorded = computed(() => {
    const date = this.recordDate();
    return date ? formatDate(date.normalized) : null;
  });
  protected readonly backsLine = computed(() => {
    const backs = this.backs();
    if (backs == null) {
      return null;
    }
    const counted = (n: number, one: string, many: string) => (n === 0 ? [] : [`${n} ${n === 1 ? one : many}`]);
    const parts = [...counted(backs.facts, 'fact', 'facts'), ...counted(backs.relationships, 'relationship', 'relationships')];
    return parts.length === 0 ? null : `Backs ${parts.join(' and ')} on this page`;
  });
}
