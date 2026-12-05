import { Component, computed, inject, input, output, signal } from '@angular/core';
import { NgTemplateOutlet } from '@angular/common';
import { RouterLink } from '@angular/router';
import { HlmBadge } from '@spartan-ng/helm/badge';
import { HlmButton } from '@spartan-ng/helm/button';
import { formatDate } from '../core/dates';
import { label } from '../core/labels';
import { FamilyEvents } from '../core/family-events';
import { RecordRef } from '../core/record-ref';
import { CitationLinkView, FactView, PersonView } from '../core/models';
import { RecordChip } from './record-chip';
import { eventLine, familyEventKin, familyEventsOf, familyEventVerb, LifeRow, lifeRows, LinePiece, OwnLifeRow, otherParticipants, ownRole, preferredFact, relatedName, stateHead } from './person-lines';

/** How many citation links of a conclusion show before "+N more" is pressed. */
const linksShown = 3;

/**
 * The person's facts in one list by date: a year column with any qualifier word above the year and the age at the time,
 * and for each fact its line, notes and citation links. A state cited by several records is one row from its first to
 * its last "as of" date.
 */
@Component({
  selector: 'app-life-list',
  imports: [NgTemplateOutlet, RouterLink, HlmBadge, HlmButton, RecordRef, RecordChip],
  template: `
    <section class="life">
      <div class="mb-2 flex flex-wrap items-center justify-between gap-2">
        <h2 class="text-xl font-semibold">Life</h2>
        @if (familyEventCount() > 0) {
          <button
            hlmBtn
            type="button"
            variant="outline"
            size="sm"
            [attr.aria-pressed]="familyEvents.shown()"
            (click)="familyEvents.toggle()"
          >Family events ({{ familyEventCount() }})</button>
        }
      </div>
      @if (person().facts.length === 0) {
        <p class="text-muted-foreground">none yet</p>
      }
      <div class="divide-y divide-border">
        @for (row of rows(); track rowId(row)) {
          <article
            class="life-row grid grid-cols-[5rem_minmax(0,1fr)] gap-3 py-2"
            [class.family]="row.kind === 'family'"
            [class.text-muted-foreground]="row.kind === 'family'"
            [id]="rowId(row)"
          >
            <div class="life-year text-right text-sm text-muted-foreground">
              @if (row.year; as year) {
                @if (year.word) {
                  <span class="qualifier block">{{ year.word }}</span>
                }
                <span class="year block text-base text-foreground">{{ year.year }}</span>
                @if (row.yearTo) {
                  <span class="to block">{{ row.yearTo }}</span>
                }
                @if (row.age) {
                  <span class="age block">{{ row.age }}</span>
                }
              }
            </div>
            @if (row.kind === 'own') {
                <div class="min-w-0">
                  <ng-container *ngTemplateOutlet="factBody; context: { $implicit: row, alternative: false }" />
                  @for (alt of row.alternatives; track alt.fact.id) {
                    <div class="alternative mt-2 border-l-2 border-border pl-3">
                      <p class="text-sm text-muted-foreground">Also recorded · not preferred</p>
                      <article [id]="rowId(alt)">
                        <ng-container *ngTemplateOutlet="factBody; context: { $implicit: alt, alternative: true }" />
                      </article>
                    </div>
                  }
                </div>
            } @else {
              <div class="life-line min-w-0">
                {{ familyKin(row.event) }}
                <a [routerLink]="['/persons', row.event.person.personId]" [fragment]="'fact-' + row.event.factId">{{ relatedName(row.event.person) }}</a>
                {{ familyVerb(row.event.type) }}, {{ formatDate(row.event.date.normalized) }}
              </div>
            }
          </article>
        }
      </div>
      @if (noBirth()) {
        <p class="gap mt-2 rounded border border-dashed border-border px-3 py-2 text-sm text-muted-foreground">No birth recorded</p>
      }
      @if (noDeath()) {
        <p class="gap mt-2 rounded border border-dashed border-border px-3 py-2 text-sm text-muted-foreground">No death or burial recorded</p>
      }
    </section>
    <ng-template #factBody let-row let-alternative="alternative">
      <div class="flex items-start gap-2">
        <div class="life-line min-w-0 flex-1">
          @for (piece of lineOf(row.fact); track $index) {@if (piece.placeId) {<a class="hover:underline" [routerLink]="['/places', piece.placeId]">{{ piece.text }}</a>} @else {{{ piece.text }}}}@if (row.fact.kind === 'event') {
            @for (other of otherParticipants(row.fact, person().id); track other.personId; let first = $first) {
              {{ first ? ' with ' : ' and ' }}<a [routerLink]="['/persons', other.personId]">{{ other.untrusted.nameAsWritten ?? other.personId }}</a>
            }
            @if (ownRole(row.fact, person().id); as role) {
              {{ ' ' }}<i class="written-role">"{{ role }}"</i>
            }
          } @else if (row.asOf.length > 0) {, as of @for (date of row.asOf; track $index; let last = $last) {@if (date.link; as link) {<a [routerLink]="['/citations', link.citationId]" [fragment]="'link-' + link.citationLinkId">{{ date.text }}</a>} @else {{{ date.text }}}{{ last ? '' : ', ' }}}}
          @if (row.fact.unsourced) {
            {{ ' ' }}<span hlmBadge variant="outline">No citation</span>
          }
          <app-record-ref class="block" recordType="fact" [recordId]="row.fact.id" />
        </div>
        @if (alternative) {
          <button hlmBtn type="button" variant="outline" size="sm" (click)="makePreferred.emit(row.fact)">Make preferred</button>
        }
        <button hlmBtn type="button" variant="ghost" size="sm" class="row-action" [attr.aria-label]="editLabel(row)" (click)="edit.emit(row.fact)">Edit</button>
      </div>
      @if (row.fact.citations.length > 0) {
        <ul class="citations mt-1 space-y-1 text-sm">
          @for (c of shownLinks(row.fact); track c.citationLinkId) {
            <li [attr.data-link]="c.citationLinkId">
              @if (c.untrusted.quote) {
                <q class="quote">{{ c.untrusted.quote }}</q>{{ ' ' }}
              }
              <app-record-chip
                [citationId]="c.citationId"
                [linkId]="c.citationLinkId"
                [recordDate]="c.recordDate"
                [locator]="c.locator"
                [sourceTitle]="c.untrusted.sourceTitle"
              />
              @if (c.untrusted.note) {
                {{ ' ' }}<span class="text-muted-foreground">{{ c.untrusted.note }}</span>
              }
            </li>
          }
        </ul>
        @if (hiddenCount(row.fact); as hidden) {
          <button type="button" class="more mt-1 text-sm text-muted-foreground hover:underline" (click)="expand(row.fact.id)">+{{ hidden }} more</button>
        }
      }
      @if (row.fact.untrusted.notes) {
        <p class="notes whitespace-pre-line text-muted-foreground">{{ row.fact.untrusted.notes }}</p>
      }
    </ng-template>
  `,
})
export class LifeList {
  protected readonly familyEvents = inject(FamilyEvents);

  readonly person = input.required<PersonView>();
  readonly edit = output<FactView>();
  /** A fact recorded as an alternative asks to be the person's preferred one of its type. */
  readonly makePreferred = output<FactView>();

  /** The facts whose links are all shown, not only the first three. */
  private readonly expanded = signal<ReadonlySet<string>>(new Set());

  protected readonly rows = computed(() => lifeRows(this.person(), this.familyEvents.shown()));

  protected readonly familyEventCount = computed(() => familyEventsOf(this.person()).length);
  protected readonly noBirth = computed(() => !preferredFact(this.person(), 'birth'));
  protected readonly noDeath = computed(
    () =>
      this.person().livingStatus !== 'living' &&
      !preferredFact(this.person(), 'death') &&
      !preferredFact(this.person(), 'burial'),
  );

  /** What the Edit button of a row is called: the type, then the year, else the value, else "undated". */
  protected editLabel(row: OwnLifeRow): string {
    const year = row.year ? [row.year.word, row.year.year].filter((p) => p).join(' ') : null;
    return `Edit ${label(row.fact.type)}, ${year ?? row.fact.untrusted.value ?? 'undated'}`;
  }

  protected rowId(row: LifeRow | OwnLifeRow): string {
    return row.kind === 'own' ? `fact-${row.fact.id}` : `family-${row.event.factId}`;
  }

  protected shownLinks(fact: FactView): CitationLinkView[] {
    return this.expanded().has(fact.id) ? fact.citations : fact.citations.slice(0, linksShown);
  }

  protected hiddenCount(fact: FactView): number {
    return this.expanded().has(fact.id) ? 0 : Math.max(0, fact.citations.length - linksShown);
  }

  protected expand(factId: string): void {
    this.expanded.update((ids) => new Set(ids).add(factId));
  }

  protected readonly familyKin = familyEventKin;
  protected readonly familyVerb = familyEventVerb;
  protected readonly relatedName = relatedName;
  protected readonly formatDate = formatDate;
  /** A fact's line: an event's type, date, place and value, or a state's type, value and place. */
  protected lineOf(fact: FactView): LinePiece[] {
    return fact.kind === 'event' ? eventLine(fact) : stateHead(fact);
  }

  protected readonly otherParticipants = otherParticipants;
  protected readonly ownRole = ownRole;
}
