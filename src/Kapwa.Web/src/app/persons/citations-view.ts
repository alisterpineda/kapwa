import { Component, computed, input, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { formatDate } from '../core/dates';
import { label } from '../core/labels';
import { PersonView } from '../core/models';
import { factLine, longLocator, namingOnly, otherParticipants, ownRole, citationCards, citationLine, relatedName, relationshipKin } from './person-lines';

/**
 * The person's conclusions regrouped by the citations behind them: one card per citation they cite, by record date, with
 * how it writes the person's name and each conclusion it supports with its quoted words; then the citations that only
 * name the person, as a count that opens to the list.
 */
@Component({
  selector: 'app-citations-view',
  imports: [RouterLink],
  template: `
    <section class="citations-view">
      <h2 class="mb-2 text-xl font-semibold">Citations</h2>
      @if (cards().length === 0 && naming().length === 0) {
        <p class="text-muted-foreground">none yet</p>
      }
      <div class="space-y-3">
        @for (card of cards(); track card.citationId) {
          <article class="citation-card rounded-lg border border-border p-3" [id]="'citation-' + card.citationId">
            <h3 class="font-medium">
              <a class="hover:underline" [routerLink]="['/citations', card.citationId]">{{ heading(card.recordDate?.normalized, card.sourceTitle) }}</a>
            </h3>
            @if (longLocator(card.locator); as where) {
              <p class="locator text-sm text-muted-foreground">{{ where }}</p>
            }
            @for (name of card.names; track name.citationNameId) {
              <p class="writes-name mt-1 text-sm">
                @if (name.untrusted.nameAsWritten) {
                  Writes the name as “{{ name.untrusted.nameAsWritten }}”@if (name.untrusted.description) {, described as “{{ name.untrusted.description }}”}
                } @else {
                  Names the person, the name not transcribed@if (name.untrusted.description) {, described as “{{ name.untrusted.description }}”}
                }
              </p>
            }
            <ul class="supports mt-2 space-y-2">
              @for (support of card.supports; track $index) {
                <li>
                  <div class="support-line">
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
                  </div>
                  @for (link of support.links; track link.citationLinkId) {
                    @if (link.untrusted.quote || link.untrusted.note) {
                      <p class="text-sm">
                        @if (link.untrusted.quote) {
                          <a class="hover:underline" [routerLink]="['/citations', link.citationId]" [fragment]="'link-' + link.citationLinkId"><q class="quote">{{ link.untrusted.quote }}</q></a>{{ ' ' }}
                        }
                        @if (link.untrusted.note) {
                          <span class="text-muted-foreground">{{ link.untrusted.note }}</span>
                        }
                      </p>
                    }
                  }
                </li>
              }
            </ul>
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
                <a class="hover:underline" [routerLink]="['/citations', citation.citationId]">{{ citation.untrusted.nameAsWritten ?? 'name not transcribed' }}</a>
                @if (citation.untrusted.description) {
                  <span>, {{ citation.untrusted.description }}</span>
                }
                in {{ citation.untrusted.sourceTitle }}@if (citation.recordDate; as recordDate) {, {{ formatDate(recordDate.normalized) }}}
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
