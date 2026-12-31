import { Component, computed, inject, input, output, signal } from '@angular/core';
import { NgTemplateOutlet } from '@angular/common';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideChevronDown, lucideChevronRight } from '@ng-icons/lucide';
import { HlmBadge } from '@spartan-ng/helm/badge';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmCollapsibleImports } from '@spartan-ng/helm/collapsible';
import { HlmDropdownMenuImports } from '@spartan-ng/helm/dropdown-menu';
import { formatDate } from '../core/dates';
import { factWords } from '../core/labels';
import { SessionService } from '../core/session.service';
import { RowMenu } from '../edit/row-menu';
import { CitationLinkView, FactView, PersonView, MemoTableItem } from '../core/models';
import { ClampedNotes } from './clamped-notes';
import { LinkChips } from './link-chips';
import { MemoLine } from './memo-line';
import { factLine, backingOf, factDate, factPlace, factTitle, familyEventKin, familyEventVerb, LifeRow, lifeRows, LinePiece, OwnLifeRow, otherParticipants, ownRole, preferredFact, relatedName } from './person-lines';
import { HlmTableImports } from '@spartan-ng/helm/table';

/** How many citation links of a fact or relationship show before "+N more" is pressed. */
const linksShown = 3;

/**
 * The person's facts in one list by date: a year column with any qualifier word above the year and the age at the time,
 * and for each fact its line, notes and citation links. A state cited by several citations is one row from its first to
 * its last "as of" date. A fact with alternatives has a line under it that opens a read-only table of every version, the
 * preferred one first; each version's menu makes it preferred or edits it.
 */
@Component({
  selector: 'app-life-list',
  imports: [HlmTableImports, NgTemplateOutlet, RouterLink, NgIcon, HlmBadge, HlmButton, HlmCollapsibleImports, HlmDropdownMenuImports, RowMenu, LinkChips, ClampedNotes, MemoLine],
  providers: [provideIcons({ lucideChevronDown, lucideChevronRight })],
  template: `
    <section class="life">
      <div class="divide-y divide-border/70">
        @for (row of rows(); track rowId(row)) {
          <article
            class="life-row grid grid-cols-[4rem_minmax(0,1fr)] gap-4 py-3"
            [class.family]="row.kind === 'family'"
            [class.text-muted-foreground]="row.kind === 'family'"
            [id]="rowId(row)"
          >
            <div class="life-year text-right text-xs tabular-nums text-muted-foreground leading-snug">
              @if (row.year; as year) {
                @if (year.word) {
                  <span class="qualifier block">{{ year.word }}</span>
                }
                <span class="year block text-sm font-medium" [class.text-foreground]="row.kind === 'own'">{{ year.year }}</span>
                @if (row.yearTo) {
                  <span class="to block">{{ row.yearTo }}</span>
                }
                @if (row.age) {
                  <span class="age block">{{ row.age }}</span>
                }
              } @else {
                <span class="undated block leading-5">undated</span>
              }
            </div>
            @if (row.kind === 'own') {
                <div class="@container min-w-0">
                  <ng-container *ngTemplateOutlet="factBody; context: { $implicit: row }" />
                  @if (row.alternatives.length > 0) {
                    <hlm-collapsible class="block" [expanded]="isOpen(row)" (expandedChange)="setOpen(row, $event)">
                      <button
                        hlmCollapsibleTrigger
                        hlmBtn
                        variant="link"
                        type="button"
                        class="versions-toggle mt-1.5 h-auto gap-1 p-0 text-xs font-normal text-muted-foreground hover:text-foreground"
                      >
                        <ng-icon [name]="isOpen(row) ? 'lucideChevronDown' : 'lucideChevronRight'" class="text-xs" aria-hidden="true" />
                        {{ row.alternatives.length + 1 }} versions of this {{ versionsNoun(row) }}
                      </button>
                      <hlm-collapsible-content [id]="'versions-' + row.fact.id" class="block">
                        @if (isOpen(row)) {
                          <div hlmTableContainer class="versions mt-2 rounded-md border">
                            <table hlmTable>
                              <thead hlmTHead>
                                <tr hlmTr>
                                  <th hlmTh scope="col">Date</th>
                                  <th hlmTh scope="col">Place</th>
                                  @if (hasDetails(row)) {
                                    <th hlmTh scope="col">Details</th>
                                  }
                                  <th hlmTh scope="col">Cited by</th>
                                  <th hlmTh scope="col" class="w-8"><span class="sr-only">Actions</span></th>
                                </tr>
                              </thead>
                              <tbody hlmTBody>
                                @for (version of versions(row); track version.fact.id; let first = $first) {
                                  <tr hlmTr class="version" [class.alternative]="!first" [attr.id]="first ? null : rowId(version)">
                                    <td hlmTd class="align-top">
                                      @if (factDate(version.fact); as date) {
                                        {{ date }}
                                      } @else {
                                        <span class="italic text-muted-foreground">not given</span>
                                      }
                                      @if (first) {
                                        <span class="mt-1 block"><span hlmBadge variant="secondary">Preferred</span></span>
                                      }
                                    </td>
                                    <td hlmTd class="align-top whitespace-normal">
                                      @if (version.fact.place; as place) {
                                        <a class="hover:underline" [routerLink]="['/places', place.id]">{{ factPlace(version.fact) }}</a>
                                      } @else {
                                        <span class="italic text-muted-foreground">not given</span>
                                      }
                                    </td>
                                    @if (hasDetails(row)) {
                                      <td hlmTd class="align-top whitespace-normal">{{ details(version.fact) }}</td>
                                    }
                                    <td hlmTd class="align-top whitespace-normal">
                                      @if (version.fact.citations.length > 0) {
                                        <app-link-chips class="@container w-56" [links]="version.fact.citations" [backing]="backing()" />
                                      } @else if (version.fact.unsourced) {
                                        <span class="uncited italic text-muted-foreground">no citation</span>
                                      }
                                      @if (version.fact.untrusted.notes) {
                                        <app-clamped-notes class="mt-1" [notes]="version.fact.untrusted.notes" />
                                      }
                                      <app-memo-line class="mt-1" [memos]="memos()" by="factIds" [recordId]="version.fact.id" />
                                    </td>
                                    <td hlmTd class="py-1 align-top">
                                      @if (session.canEdit()) {
                                        <app-row-menu [label]="'Actions for ' + versionLabel(version)" [menu]="versionMenu" [data]="{ $implicit: version.fact, first: first }" />
                                      }
                                    </td>
                                  </tr>
                                }
                              </tbody>
                            </table>
                          </div>
                        }
                      </hlm-collapsible-content>
                    </hlm-collapsible>
                  }
                </div>
            } @else {
              <div class="life-line flex min-w-0 items-baseline gap-2">
                <span class="mt-1.5 size-1.5 shrink-0 rounded-full bg-border" aria-hidden="true"></span>
                <span class="min-w-0">
                  {{ familyKin(row.event) }}
                  <a [routerLink]="['/persons', row.event.person.personId]" [fragment]="'fact-' + row.event.factId">{{ relatedName(row.event.person) }}</a>
                  {{ familyVerb(row.event.type) }}, {{ formatDate(row.event.date.normalized) }}
                </span>
              </div>
            }
          </article>
        }
      </div>
      @if (noBirth()) {
        <div class="grid grid-cols-[4rem_minmax(0,1fr)] gap-4 border-t border-border/70 py-2.5 text-xs text-muted-foreground">
          <span class="text-right" aria-hidden="true">—</span>
          <p class="gap">No birth recorded</p>
        </div>
      }
      @if (noDeath()) {
        <div class="grid grid-cols-[4rem_minmax(0,1fr)] gap-4 border-t border-border/70 py-2.5 text-xs text-muted-foreground">
          <span class="text-right" aria-hidden="true">—</span>
          <p class="gap">No death or burial recorded</p>
        </div>
      }
    </section>
    <ng-template #versionMenu let-fact let-first="first">
      <hlm-dropdown-menu class="min-w-40">
        @if (!first) {
          <button hlmDropdownMenuItem type="button" (triggered)="prefer(fact)">Make preferred</button>
        }
        <button hlmDropdownMenuItem type="button" (triggered)="edit.emit(fact)">Edit fact</button>
      </hlm-dropdown-menu>
    </ng-template>
    <ng-template #factBody let-row>
      <div class="flex items-start gap-2">
        <div class="life-line min-w-0 flex-1 leading-snug">
          @for (piece of lineOf(row.fact); track $index; let first = $first) {@if (piece.placeId) {<a class="hover:underline" [routerLink]="['/places', piece.placeId]">{{ piece.text }}</a>} @else if (first) {<span class="font-medium">{{ piece.text }}</span>} @else {{{ piece.text }}}}@if (row.fact.kind === 'event') {
            @for (other of otherParticipants(row.fact, person().id); track other.personId; let first = $first) {
              {{ first ? ' with ' : ' and ' }}<a [routerLink]="['/persons', other.personId]">{{ other.untrusted.nameAsWritten ?? other.personId }}</a>
            }
            @if (ownRole(row.fact, person().id); as role) {
              {{ ' ' }}<i class="written-role text-muted-foreground">"{{ role }}"</i>
            }
          } @else if (row.fact.date && row.asOf[0]; as date) {, as of @if (date.link; as link) {<a [routerLink]="['/citations', link.citationId]" [fragment]="'link-' + link.citationLinkId">{{ date.text }}</a>} @else {{{ date.text }}}}
          @if (row.fact.unsourced) {
            <span class="text-xs text-muted-foreground">{{ ' · ' }}<span class="uncited">no citation</span></span>
          }
        </div>
        @if (session.canEdit()) {
          <button hlmBtn type="button" variant="ghost" size="xs" class="row-action -my-1" [attr.aria-label]="editLabel(row)" (click)="edit.emit(row.fact)">Edit</button>
        }
      </div>
      @if (row.fact.citations.length > 0) {
        <app-link-chips class="mt-1.5" [links]="shownLinks(row.fact)" [backing]="backing()" />
        @if (hiddenCount(row.fact); as hidden) {
          <button hlmBtn variant="link" type="button" class="more mt-1 h-auto p-0 text-xs font-normal text-muted-foreground hover:text-foreground" (click)="expand(row.fact.id)">+{{ hidden }} more</button>
        }
      }
      @if (row.fact.untrusted.notes) {
        <app-clamped-notes class="mt-1" [notes]="row.fact.untrusted.notes" />
      }
      <app-memo-line class="mt-1" [memos]="memos()" by="factIds" [recordId]="row.fact.id" />
    </ng-template>
  `,
})
export class LifeList {
  protected readonly session = inject(SessionService);
  readonly person = input.required<PersonView>();
  /** The memos linked to the person, each named on the rows of the facts it links to. */
  readonly memos = input<MemoTableItem[]>([]);
  protected readonly backing = computed(() => backingOf(this.person()));
  readonly edit = output<FactView>();
  /** A fact recorded as an alternative asks to be the person's preferred one of its type. */
  readonly makePreferred = output<FactView>();

  /** The rows whose versions table was opened (true) or closed (false) by hand, by the preferred fact's ID. */
  private readonly toggled = signal<ReadonlyMap<string, boolean>>(new Map());
  private readonly fragment = toSignal(inject(ActivatedRoute).fragment);

  /** The facts whose links are all shown, not only the first three. */
  private readonly expanded = signal<ReadonlySet<string>>(new Set());

  protected readonly rows = computed(() => lifeRows(this.person()));

  protected readonly noBirth = computed(() => !preferredFact(this.person(), 'birth'));
  /** A living person known from a birth or baptism date is not asked for a death. */
  private readonly livingByDate = computed(() => {
    const life = this.person().lifeStatus;
    return life?.status === 'living' && (life.reason === 'birth' || life.reason === 'baptism');
  });

  protected readonly noDeath = computed(
    () =>
      !this.livingByDate() &&
      !preferredFact(this.person(), 'death') &&
      !preferredFact(this.person(), 'burial'),
  );

  /** What the Edit button of a row is called: the type, then the year, else the value, else "undated". */
  protected editLabel(row: OwnLifeRow): string {
    const year = row.year ? [row.year.word, row.year.year].filter((p) => p).join(' ') : null;
    return `Edit ${factTitle(this.person(), row.fact)}, ${year ?? factWords(row.fact.type, row.fact.untrusted) ?? 'undated'}`;
  }

  /** Whether a row's versions table is open: as toggled by hand, else open only when the URL names one of its alternatives. */
  protected isOpen(row: OwnLifeRow): boolean {
    return this.toggled().get(row.fact.id) ?? row.alternatives.some((alt) => this.fragment() === this.rowId(alt));
  }

  protected setOpen(row: OwnLifeRow, open: boolean): void {
    this.toggled.update((map) => new Map(map).set(row.fact.id, open));
  }

  /** Asks for a version to be preferred, its table staying open when the row comes back with it first. */
  protected prefer(fact: FactView): void {
    this.toggled.update((map) => new Map(map).set(fact.id, true));
    this.makePreferred.emit(fact);
  }

  /** The preferred fact, then its alternatives in the server's order. */
  protected versions(row: OwnLifeRow): OwnLifeRow[] {
    return [row, ...row.alternatives];
  }

  /** What the versions line calls the fact: its type in lower case, as in "2 versions of this baptism". */
  protected versionsNoun(row: OwnLifeRow): string {
    return factTitle(this.person(), row.fact).toLowerCase();
  }

  /** A version's value and the role the record writes for the person, apart by a comma. */
  protected details(fact: FactView): string {
    const role = ownRole(fact, this.person().id);
    return [factWords(fact.type, fact.untrusted), role ? `"${role}"` : null].filter((p) => p).join(', ');
  }

  /** Whether any version of a row has a value or a written role, so the table needs its Details column. */
  protected hasDetails(row: OwnLifeRow): boolean {
    return this.versions(row).some((version) => this.details(version.fact) !== '');
  }

  /** What a version's menu button names it: the type and the date, else "undated". */
  protected versionLabel(version: OwnLifeRow): string {
    return `${factTitle(this.person(), version.fact)}, ${factDate(version.fact) ?? 'undated'}`;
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
  protected readonly factDate = factDate;
  protected readonly factPlace = factPlace;
  /** A fact's line: an event's type, date, place and value, or a state's type, value and place. */
  protected lineOf(fact: FactView): LinePiece[] {
    return factLine(this.person(), fact);
  }

  protected readonly otherParticipants = otherParticipants;
  protected readonly ownRole = ownRole;
}
