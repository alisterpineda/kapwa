import { Component, computed, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideFileText } from '@ng-icons/lucide';
import { HlmBadge } from '@spartan-ng/helm/badge';
import { HlmHoverCardImports } from '@spartan-ng/helm/hover-card';
import { formatDate } from '../core/dates';
import { CitationLocatorView, DateView } from '../core/models';
import { Backing, chipName, chipText, longLocator } from './person-lines';

/**
 * A short link to one citation: "Marriage 1914 · no. 85". It opens the citation, at the citation link when it stands
 * for one, and its accessible name gives the record date, the source title and the locator in words.
 */
@Component({
  selector: 'app-citation-chip',
  imports: [RouterLink, NgIcon, HlmBadge, HlmHoverCardImports],
  providers: [provideIcons({ lucideFileText })],
  // The chip is never wider than the row it sits in: a long locator is cut off with an ellipsis, and the citation shows it whole.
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
        class="citation-chip max-w-full min-w-0 shrink bg-secondary/80 text-muted-foreground font-normal no-underline [a]:hover:bg-accent [a]:hover:text-foreground"
        [routerLink]="['/citations', citationId()]"
        [fragment]="linkId() ? 'link-' + linkId() : undefined"
        [attr.aria-label]="name()"
        ><ng-icon
          name="lucideFileText"
          data-icon="inline-start"
          class="shrink-0 text-muted-foreground transition-colors group-hover/badge:text-foreground"
          aria-hidden="true"
        /><span class="truncate">{{ text() }}</span></a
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
  /** How many facts and relationships on the page the citation backs, or null where the page has no such count. */
  readonly backs = input<Backing | null | undefined>(null);

  protected readonly text = computed(() => chipText(this.recordDate(), this.locator(), this.recordEvent()));
  protected readonly name = computed(() => chipName(this.recordDate(), this.sourceTitle(), this.locator(), this.recordEvent()));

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
