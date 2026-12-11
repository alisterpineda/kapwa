import { Component, computed, input, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { ClampedNotes } from './clamped-notes';
import { formatDate } from '../core/dates';
import { label } from '../core/labels';
import { PersonView } from '../core/models';
import { ageAt, factLine, longLocator, namingOnly, otherParticipants, ownRole, citationCards, citationLine, relatedName, relationshipKin, yearText } from './person-lines';

/**
 * The person's conclusions regrouped by the citations behind them: one row per citation they cite, by record date, laid
 * out as Life's rows are, with the record's year and the person's age then in the year column, how the citation writes
 * the person's name, and each conclusion it supports indented under it; then the citations that only name the person,
 * as a count that opens to the list.
 */
@Component({
  selector: 'app-citations-view',
  imports: [RouterLink, ClampedNotes],
  template: `
    <section class="citations-view">
      @if (cards().length === 0 && naming().length === 0) {
        <p class="text-muted-foreground">none yet</p>
      }
      <div class="divide-y divide-border">
        @for (card of cards(); track card.citationId) {
          <article class="citation-row grid grid-cols-[5rem_minmax(0,1fr)] gap-3 py-2" [id]="'citation-' + card.citationId">
            <div class="citation-year text-right text-sm text-muted-foreground">
              @if (card.recordDate && yearText(card.recordDate); as year) {
                @if (year.word) {
                  <span class="qualifier block">{{ year.word }}</span>
                }
                <span class="year block text-base text-foreground">{{ year.year }}</span>
                @if (ageAt(person(), card.recordDate); as age) {
                  <span class="age block">{{ age }}</span>
                }
              } @else {
                <span class="undated block leading-6">undated</span>
              }
            </div>
            <div class="min-w-0">
              <h3 class="font-medium">
                <a class="no-underline hover:underline" [routerLink]="['/citations', card.citationId]">{{ heading(card.recordDate?.normalized, card.sourceTitle) }}</a>
              </h3>
              @if (longLocator(card.locator); as where) {
                <p class="locator text-sm text-muted-foreground">{{ where }}</p>
              }
              @for (name of card.names; track name.citationNameId) {
                <p class="writes-name mt-1 text-sm text-muted-foreground">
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
              <ul class="supports mt-2 space-y-1 border-l-2 border-border pl-3">
                @for (support of card.supports; track $index) {
                  <li class="support-line">
                    @if (support.kind === 'fact') {
                      @for (piece of factLine(person(), support.fact); track $index) {@if (piece.placeId) {<a class="hover:underline" [routerLink]="['/places', piece.placeId]">{{ piece.text }}</a>} @else {{{ piece.text }}}}
                      @for (other of otherParticipants(support.fact, person().id); track other.personId; let first = $first) {
                        {{ first ? ' with ' : ' and ' }}<a [routerLink]="['/persons', other.personId]">{{ other.untrusted.nameAsWritten ?? other.personId }}</a>
                      }
                      @if (ownRole(support.fact, person().id); as role) {
                        {{ ' ' }}<i class="written-role">"{{ role }}"</i>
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
            </div>
          </article>
        }
      </div>
      @if (namingCitations() > 0) {
        <p class="naming-only mt-3 text-sm text-muted-foreground">
          {{ namingLine() }}
          @if (!namingShown()) {
            {{ ' ' }}<button type="button" class="hover:underline" (click)="namingShown.set(true)">Show them</button>
          }
        </p>
        @if (namingShown()) {
          <ul class="named-in mt-1 divide-y divide-border">
            @for (citation of naming(); track citation.citationNameId) {
              <li class="py-1.5">
                <a class="no-underline hover:underline" [routerLink]="['/citations', citation.citationId]">{{ citation.untrusted.nameAsWritten ?? 'name not transcribed' }}</a>
                in {{ citation.untrusted.sourceTitle }}@if (citation.recordDate; as recordDate) {, {{ formatDate(recordDate.normalized) }}}@if (citation.untrusted.notes) {. Notes: {{ citation.untrusted.notes }}}
              </li>
            }
          </ul>
        }
      }
    </section>
  `,
})
export class CitationsView {
  readonly person = input.required<PersonView>();

  protected readonly cards = computed(() => citationCards(this.person()));
  protected readonly naming = computed(() => namingOnly(this.person()));
  /** How many distinct citations name the person and support no conclusion. */
  protected readonly namingCitations = computed(() => new Set(this.naming().map((n) => n.citationId)).size);
  protected readonly namingShown = signal(false);

  protected readonly namingLine = computed(() =>
    this.namingCitations() === 1
      ? '1 more citation names this person and supports no conclusion'
      : `${this.namingCitations()} more citations name this person and support no conclusion`,
  );

  protected readonly formatDate = formatDate;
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

  /** A card's heading: the record date in words and the source title, for what it has. */
  protected heading(recordDate: string | undefined, sourceTitle: string | null): string {
    return citationLine(recordDate, sourceTitle) || 'Citation';
  }
}
