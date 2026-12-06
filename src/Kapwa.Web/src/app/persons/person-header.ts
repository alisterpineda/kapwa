import { Component, computed, input, output } from '@angular/core';
import { HlmButton } from '@spartan-ng/helm/button';
import { label, livingLabel, sexLabel } from '../core/labels';
import { PersonView } from '../core/models';
import { familySearchUrl, identityParts, lifeLine, recordLine, recordsOf, yearOf } from './person-lines';
import { RecordChip } from './record-chip';

/** The most records the strip lists one by one; past this it gives their count and the span of their years. */
const listedRecords = 5;

/**
 * What the page says first about a person: when they lived, who they were, their sex, living status and external
 * IDs, and the records their conclusions rest on.
 */
@Component({
  selector: 'app-person-header',
  imports: [RecordChip, HlmButton],
  template: `
    <p class="life-line text-lg">{{ life() }}</p>
    @if (identity(); as text) {
      <p class="identity">{{ text }}</p>
    }
    <p class="meta text-sm text-muted-foreground">
      {{ sexLabel(person().sex) }} · {{ livingLabel(person().livingStatus) }}@for (id of person().externalIds; track $index) {{{ ' · ' }}@if (id.system === 'familysearch') {<a class="hover:underline" target="_blank" rel="noopener noreferrer" [href]="familySearchUrl(id.untrusted.value)">FamilySearch {{ id.untrusted.value }}</a>} @else {{{ label(id.system) }} {{ id.untrusted.value }}}}
    </p>
    <div class="evidence-strip text-sm text-muted-foreground">
      @if (records().length === 0) {
        No records cited yet
      } @else {
        <span class="rests-on">Rests on {{ records().length }} {{ records().length === 1 ? 'record' : 'records' }}</span>
        @if (records().length <= listedRecords) {
          <ul class="records">
            @for (record of records(); track record.citationId) {
              <li>
                <app-record-chip
                  [citationId]="record.citationId"
                  [linkId]="record.link.citationLinkId"
                  [recordDate]="record.recordDate"
                  [locator]="record.locator"
                  [sourceTitle]="record.sourceTitle"
                />
                {{ recordLine(record.recordDate?.normalized, record.sourceTitle) }}
              </li>
            }
          </ul>
        } @else if (yearSpan(); as span) {
          <span class="record-years">{{ ' ' + span }}</span>
        }
        <span class="cited">{{ ' · ' + citedLine() }}</span>
        @if (records().length > listedRecords) {
          {{ ' ' }}<button hlmBtn type="button" variant="link" size="sm" class="h-auto p-0" (click)="openRecords.emit()">Open Records</button>
        }
      }
    </div>
  `,
})
export class PersonHeader {
  readonly person = input.required<PersonView>();
  /** The strip asks for the person's conclusions by record, when it has too many records to list. */
  readonly openRecords = output<void>();

  protected readonly listedRecords = listedRecords;
  protected readonly sexLabel = sexLabel;
  protected readonly livingLabel = livingLabel;
  protected readonly label = label;
  protected readonly familySearchUrl = familySearchUrl;

  protected readonly life = computed(() => lifeLine(this.person()));
  protected readonly identity = computed(() => identityParts(this.person()).join(' · '));
  protected readonly records = computed(() => recordsOf(this.person()));

  /** "<first year>–<last year>" of the dated records, one year when they share it, or null when none is dated. */
  protected readonly yearSpan = computed(() => {
    const years = this.records()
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

  protected readonly recordLine = recordLine;
}
