import { NgTemplateOutlet } from '@angular/common';
import { Component, computed, input, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideChevronDown, lucideChevronRight } from '@ng-icons/lucide';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmCollapsibleImports } from '@spartan-ng/helm/collapsible';
import { ClampedNotes } from './clamped-notes';
import { label } from '../core/labels';
import { PersonView } from '../core/models';
import {
  CitationCard,
  ageAt,
  factLine,
  longLocator,
  namingOnly,
  otherParticipants,
  ownRole,
  citationCards,
  citationLine,
  relatedName,
  relationshipKin,
  yearText,
} from './person-lines';

/** What a row of the view shows: a citation, how it writes the person's name and the facts and relationships it supports. */
type CitationRow = Pick<CitationCard, 'citationId' | 'recordDate' | 'locator' | 'sourceTitle' | 'names' | 'supports'>;

/**
 * The person's facts and relationships regrouped by the citations behind them: one row per citation they cite, by record date, laid
 * out as Life's rows are, with the record's year and the person's age then in the year column, how the citation writes
 * the person's name, and each fact and relationship it supports indented under it; then the citations that only name the person,
 * as a count that opens to rows of the same kind.
 */
@Component({
  selector: 'app-citations-view',
  imports: [NgTemplateOutlet, RouterLink, NgIcon, HlmButton, HlmCollapsibleImports, ClampedNotes],
  providers: [provideIcons({ lucideChevronDown, lucideChevronRight })],
  template: `
    <section class="citations-view">
      @if (cards().length === 0 && naming().length === 0) {
        <p class="py-3 text-xs text-muted-foreground">none yet</p>
      }
      <div class="divide-y divide-border/70">
        @for (card of cards(); track card.citationId) {
          <ng-container *ngTemplateOutlet="citationRow; context: { $implicit: card }" />
        }
        @if (namingRows().length > 0) {
          <hlm-collapsible class="block" [expanded]="namingShown()" (expandedChange)="namingShown.set($event)">
            <div class="naming-only grid grid-cols-[4rem_minmax(0,1fr)] gap-4 py-3">
              <div></div>
              <button
                hlmCollapsibleTrigger
                hlmBtn
                variant="link"
                type="button"
                class="naming-toggle h-auto justify-self-start gap-1 p-0 text-left text-xs font-normal text-muted-foreground hover:text-foreground"
              >
                <ng-icon [name]="namingShown() ? 'lucideChevronDown' : 'lucideChevronRight'" class="text-xs" aria-hidden="true" />
                {{ namingLine() }}
              </button>
            </div>
            <hlm-collapsible-content id="named-in" class="block">
              @if (namingShown()) {
                <div class="named-in divide-y divide-border/70">
                  @for (row of namingRows(); track row.citationId) {
                    <ng-container *ngTemplateOutlet="citationRow; context: { $implicit: row }" />
                  }
                </div>
              }
            </hlm-collapsible-content>
          </hlm-collapsible>
        }
      </div>
    </section>

    <ng-template #citationRow let-row>
      <article class="citation-row grid grid-cols-[4rem_minmax(0,1fr)] gap-4 py-3" [id]="'citation-' + row.citationId">
        <div class="citation-year text-right text-xs tabular-nums text-muted-foreground leading-snug">
          @if (row.recordDate && yearText(row.recordDate); as year) {
            @if (year.word) {
              <span class="qualifier block">{{ year.word }}</span>
            }
            <span class="year block text-sm font-medium text-foreground">{{ year.year }}</span>
            @if (ageAt(person(), row.recordDate); as age) {
              <span class="age block">{{ age }}</span>
            }
          } @else {
            <span class="undated block leading-5">undated</span>
          }
        </div>
        <div class="min-w-0">
          <h3 class="text-sm font-medium leading-snug">
            <a class="no-underline hover:underline" [routerLink]="['/citations', row.citationId]">{{ heading(row.recordDate?.normalized, row.sourceTitle) }}</a>
          </h3>
          @if (longLocator(row.locator); as where) {
            <p class="locator mt-0.5 text-xs text-muted-foreground">{{ where }}</p>
          }
          @for (name of row.names; track name.citationNameId) {
            <p class="writes-name mt-0.5 text-xs text-muted-foreground">
              @if (name.untrusted.nameAsWritten) {
                Writes the name as “{{ name.untrusted.nameAsWritten }}”
              } @else {
                Names the person, the name not transcribed
              }
            </p>
            @if (name.untrusted.notes) {
              <app-clamped-notes [notes]="name.untrusted.notes" />
            }
          }
          @if (row.supports.length > 0) {
            <ul class="supports mt-2 space-y-1 border-l-2 border-border pl-3 text-xs">
              @for (support of row.supports; track $index) {
                <li class="support-line">
                  @if (support.kind === 'fact') {
                    @for (piece of factLine(person(), support.fact); track $index) {@if (piece.placeId) {<a class="hover:underline" [routerLink]="['/places', piece.placeId]">{{ piece.text }}</a>} @else {{{ piece.text }}}}
                    @for (other of otherParticipants(support.fact, person().id); track other.personId; let first = $first) {
                      {{ first ? ' with ' : ' and ' }}<a [routerLink]="['/persons', other.personId]">{{ other.untrusted.nameAsWritten ?? other.personId }}</a>
                    }
                    @if (ownRole(support.fact, person().id); as role) {
                      {{ ' ' }}<i class="written-role text-muted-foreground">"{{ role }}"</i>
                    }
                  } @else {
                    @let rel = support.relationship;
                    {{ relationshipKin(person(), rel) }} of
                    <a [routerLink]="['/persons', rel.otherPerson.personId]">@if (rel.status === 'disproven') {<s>{{ relatedName(rel.otherPerson) }}</s>} @else {{{ relatedName(rel.otherPerson) }}}</a>
                    @if (rel.relationshipType !== 'birth') {
                      {{ ' (' + label(rel.relationshipType) + ')' }}
                    }
                    @if (rel.status === 'disproven' || rel.status === 'challenged') {
                      {{ ' ' + rel.status }}
                    }
                  }
                </li>
              }
            </ul>
          }
        </div>
      </article>
    </ng-template>
  `,
})
export class CitationsView {
  readonly person = input.required<PersonView>();

  protected readonly cards = computed(() => citationCards(this.person()));
  protected readonly naming = computed(() => namingOnly(this.person()));
  /** The citations that name the person and support none of their facts or relationships, one row each, with every name of the person in it. */
  protected readonly namingRows = computed(() => {
    const rows = new Map<string, CitationRow>();
    for (const name of this.naming()) {
      const row = rows.get(name.citationId);
      if (row) {
        row.names.push(name);
      } else {
        rows.set(name.citationId, {
          citationId: name.citationId,
          recordDate: name.recordDate ?? null,
          locator: name.locator ?? null,
          sourceTitle: name.untrusted.sourceTitle,
          names: [name],
          supports: [],
        });
      }
    }
    return [...rows.values()];
  });
  protected readonly namingShown = signal(false);

  /** What the toggle says: "more" only when cited citations are listed above it. */
  protected readonly namingLine = computed(() => {
    const count = this.namingRows().length;
    const more = this.cards().length > 0 ? 'more ' : '';
    return count === 1
      ? `1 ${more}citation names this person and supports no fact or relationship`
      : `${count} ${more}citations name this person and support no fact or relationship`;
  });

  protected readonly yearText = yearText;
  protected readonly ageAt = ageAt;
  protected readonly longLocator = longLocator;
  protected readonly relationshipKin = relationshipKin;
  protected readonly relatedName = relatedName;
  protected readonly label = label;
  /** A supporting fact's line as Life words it, with whom an event was with and the role the record writes. */
  protected readonly factLine = factLine;
  protected readonly otherParticipants = otherParticipants;
  protected readonly ownRole = ownRole;

  /** A row's heading: the record date in words and the source title, for what it has. */
  protected heading(recordDate: string | undefined, sourceTitle: string | null): string {
    return citationLine(recordDate, sourceTitle) || 'Citation';
  }
}
