import { NgTemplateOutlet } from '@angular/common';
import { Component, inject, signal } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { HlmAlert } from '@spartan-ng/helm/alert';
import { HlmDialogService } from '@spartan-ng/helm/dialog';
import { Observable, Subject } from 'rxjs';
import type { ComponentType } from '@angular/cdk/portal';
import { HlmBadge } from '@spartan-ng/helm/badge';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmCardImports } from '@spartan-ng/helm/card';
import { HlmDropdownMenuImports } from '@spartan-ng/helm/dropdown-menu';
import { RowMenu } from '../edit/row-menu';
import { ApiService } from '../core/api.service';
import { EditService, writeMessage } from '../core/edit.service';
import { NameView, NewRelative, PersonView, RelatedPersonView } from '../core/models';
import { formatDate } from '../core/dates';
import { kinWord, label, livingLabel, sexLabel, unnamedPersonName } from '../core/labels';
import { loadByRoute, namePageWhenLoaded, readyValue, scrollToFragmentWhenReady } from '../core/route-load';
import { LoadFailed } from '../core/load-failed';
import { RecordRef } from '../core/record-ref';
import { ConfirmContext } from '../edit/confirm-dialog';
import { confirmThen, openEditDialog } from '../edit/open-dialog';
import { FactDialog, factContext } from '../edit/fact-dialog';
import { RelationshipDialog, relationshipContext } from '../edit/relationship-dialog';
import { CitationList } from './citation-list';
import { PersonDetailsDialog } from './person-details-dialog';
import { PersonNameDialog } from './person-name-dialog';
import { RelativeDialog } from './relative-dialog';

@Component({
  imports: [NgTemplateOutlet, LoadFailed, RouterLink, RecordRef, CitationList, HlmAlert, HlmBadge, HlmButton, HlmCardImports, HlmDropdownMenuImports, RowMenu],
  templateUrl: './person.page.html',
})
export class PersonPage {
  private readonly api = inject(ApiService);
  private readonly edits = inject(EditService);
  private readonly dialogs = inject(HlmDialogService);
  private readonly router = inject(Router);
  /** Fires when a write has succeeded, so the page loads again. */
  protected readonly saved = new Subject<void>();

  protected readonly state = loadByRoute((params) => this.api.person(params.get('personId') ?? ''), this.saved);
  /** What went wrong with the last remove, reorder or delete, which have no dialog to say it in. */
  protected readonly actionMessage = signal<string | null>(null);
  protected readonly readyPerson = readyValue(this.state);

  protected readonly personName = personName;
  protected readonly kinWord = kinWord;
  protected readonly label = label;
  protected readonly formatDate = formatDate;
  protected readonly sexLabel = sexLabel;
  protected readonly livingLabel = livingLabel;

  constructor() {
    scrollToFragmentWhenReady(this.state);
    namePageWhenLoaded(this.state, 'personId', personName);
  }

  protected editDetails(person: PersonView): void {
    this.open(PersonDetailsDialog, { personId: person.id, sex: person.sex, livingStatus: person.livingStatus });
  }

  protected addName(person: PersonView): void {
    this.open(PersonNameDialog, { personId: person.id });
  }

  protected editName(person: PersonView, name: NameView): void {
    this.open(PersonNameDialog, { personId: person.id, name });
  }

  protected removeName(name: NameView): void {
    this.confirm(
      { title: 'Remove name', text: `Remove the name "${name.untrusted.nameAsWritten ?? ''}" from this person?`, confirmLabel: 'Remove' },
      () => this.edits.deletePersonName(name.id),
      () => this.saved.next(),
    );
  }

  /** Puts a name first by sending the full order of the person's names with it at the front. */
  protected makePreferred(person: PersonView, name: NameView): void {
    const ids = [name.id, ...person.names.filter((n) => n.id !== name.id).map((n) => n.id)];
    this.actionMessage.set(null);
    this.edits.orderPersonNames(person.id, ids).subscribe({
      next: () => this.saved.next(),
      error: (error: unknown) => this.actionMessage.set(writeMessage(error)),
    });
  }

  protected addRelative(person: PersonView, relation: NewRelative['relation']): void {
    this.open(RelativeDialog, { personId: person.id, relation });
  }

  protected editFact(fact: Fact): void {
    this.open(FactDialog, factContext(fact));
  }

  protected removeFact(fact: Fact): void {
    this.confirm(
      { title: 'Remove fact', text: 'Remove this fact? Its citation links are removed with it.', confirmLabel: 'Remove' },
      () => this.edits.deleteFact(fact.id),
      () => this.saved.next(),
    );
  }

  protected editRelationship(rel: PersonView['relationships'][number]): void {
    this.open(RelationshipDialog, relationshipContext(rel));
  }

  protected removeRelationship(rel: PersonView['relationships'][number]): void {
    this.confirm(
      { title: 'Remove relationship', text: 'Remove this relationship? Its citation links are removed with it.', confirmLabel: 'Remove' },
      () => this.edits.deleteRelationship(rel.id),
      () => this.saved.next(),
    );
  }

  protected deletePerson(person: PersonView): void {
    this.confirm(
      {
        title: 'Delete person',
        text: 'This deletes the person with their names, their external IDs, the facts and relationships they are on and those rows\' citation links. Names in citations that point at them are unlinked and stay in their citations.',
        confirmLabel: 'Delete person',
      },
      () => this.edits.deletePerson(person.id),
      () => void this.router.navigateByUrl('/'),
    );
  }

  private open(component: ComponentType<unknown>, context: object): void {
    openEditDialog(this.dialogs, component, context, () => this.saved.next());
  }

  private confirm(context: ConfirmContext, action: () => Observable<unknown>, done: () => void): void {
    this.actionMessage.set(null);
    confirmThen(this.dialogs, context, action, done, (message) => this.actionMessage.set(message));
  }

  protected factDate(fact: Fact): string | null {
    return fact.date ? formatDate(fact.date.normalized) : fact.untrusted.dateAsWritten;
  }

  protected factPlace(fact: Fact): string | null {
    return fact.place?.untrusted.name ?? fact.untrusted.placeAsWritten;
  }

  /** Events by date, undated last; equal dates keep the server's order. */
  protected events(person: PersonView): Fact[] {
    return byDate(person.facts.filter((f) => f.kind === 'event'));
  }

  /**
   * One line per state fact, ordered by type label then the earliest of its dates, undated last.
   * A fact with a date of its own is as of that date alone; otherwise it is as of each distinct record date of its citations.
   */
  protected states(person: PersonView): StateLine[] {
    const lines = person.facts
      .filter((f) => f.kind === 'state')
      .map((fact): StateLine => ({ fact, asOf: this.asOf(fact) }));
    return lines.sort(
      (a, b) => label(a.fact.type).localeCompare(label(b.fact.type)) || compareSortText(a.asOf[0]?.sortDate, b.asOf[0]?.sortDate),
    );
  }

  private asOf(fact: Fact): AsOf[] {
    const own = this.factDate(fact);
    const first = fact.citations[0];
    if (own !== null) {
      return [{ text: own, sortDate: fact.date?.sortDate ?? null, link: first }];
    }
    const found = new Map<string, AsOf>();
    for (const link of fact.citations) {
      const date = link.recordDate;
      if (date && !found.has(date.normalized)) {
        found.set(date.normalized, { text: formatDate(date.normalized), sortDate: date.sortDate, link });
      }
    }
    return [...found.values()].sort((a, b) => compareSortText(a.sortDate, b.sortDate));
  }

  /** A fact's place as a line piece: a link to its page when the fact names a place record. */
  private placePiece(fact: Fact): LinePiece | null {
    const text = this.factPlace(fact);
    return text ? { text, placeId: fact.place?.id } : null;
  }

  protected eventLine(fact: Fact): LinePiece[] {
    const date = this.factDate(fact);
    const value = fact.untrusted.value;
    return this.line(label(fact.type), [date ? { text: date } : null, this.placePiece(fact), value ? { text: value } : null]);
  }

  /** The line up to "as of": the type, then the value and the place. */
  protected stateHead(fact: Fact): LinePiece[] {
    const value = fact.untrusted.value;
    const shown = fact.type === 'marital_status' && value ? label(value) : value;
    return this.line(label(fact.type), [shown ? { text: shown } : null, this.placePiece(fact)]);
  }

  /** The type, then a colon and the pieces that exist, apart by commas. */
  private line(type: string, pieces: (LinePiece | null)[]): LinePiece[] {
    const present = pieces.filter((p): p is LinePiece => p !== null);
    if (present.length === 0) {
      return [{ text: type }];
    }
    return [{ text: `${type}: ` }, ...present.flatMap((p, i) => (i === 0 ? [p] : [{ text: ', ' }, p]))];
  }

  protected otherParticipants(fact: Fact, personId: string): Fact['participants'] {
    return fact.type === 'marriage' ? fact.participants.filter((p) => p.personId !== personId) : [];
  }

  protected ownRole(fact: Fact, personId: string): string | null {
    return fact.participants.find((p) => p.personId === personId)?.untrusted.roleAsWritten ?? null;
  }

  /** Parent and child rows by the viewed person's own role; otherRole is the role the other person has. */
  protected familyGroups(person: PersonView): FamilyGroup[] {
    const groups: FamilyGroup[] = [
      { heading: 'Parents', otherRole: 'parent', rows: person.relationships.filter((r) => r.role === 'child') },
      { heading: 'Children', otherRole: 'child', rows: person.relationships.filter((r) => r.role === 'parent') },
    ];
    return groups.filter((g) => g.rows.length > 0);
  }

  protected groupFor(groups: FamilyGroup[], otherRole: FamilyGroup['otherRole']): FamilyGroup | undefined {
    return groups.find((g) => g.otherRole === otherRole);
  }

  /** The lines of a group: the children by their other parents, the parents as one line. */
  protected familyLines(group: FamilyGroup): ChildGroup[] {
    return group.otherRole === 'child' ? this.childGroups(group.rows) : [{ heading: 'none', coParents: [], rows: group.rows }];
  }

  /** The other people of the person's marriage facts, each once, in the order of their first marriage fact. */
  protected spouses(person: PersonView): Fact['participants'] {
    const spouses: Fact['participants'] = [];
    for (const fact of this.events(person)) {
      for (const other of this.otherParticipants(fact, person.id)) {
        if (!spouses.some((s) => s.personId === other.personId)) {
          spouses.push(other);
        }
      }
    }
    return spouses;
  }

  /**
   * The rows in groups by who else is a parent of the child, in the order each group's first row comes.
   * Rows with no other parent come last; when no row has one, all the rows are one group with no heading.
   */
  protected childGroups(rows: PersonView['relationships']): ChildGroup[] {
    const groups = new Map<string, ChildGroup>();
    for (const row of rows) {
      const coParents = [...row.coParents].sort((a, b) => a.personId.localeCompare(b.personId));
      const key = coParents.map((p) => p.personId).join(',');
      const group = groups.get(key) ?? { heading: 'none', coParents, rows: [] };
      group.rows.push(row);
      groups.set(key, group);
    }
    const all = [...groups.values()];
    const recorded = all.filter((g) => g.coParents.length > 0);
    const unrecorded = all.filter((g) => g.coParents.length === 0);
    if (recorded.length === 0) {
      return unrecorded.map((g) => ({ ...g, heading: 'none' }));
    }
    return [
      ...recorded.map((g): ChildGroup => ({ ...g, heading: 'with' })),
      ...unrecorded.map((g): ChildGroup => ({ ...g, heading: 'unrecorded' })),
    ];
  }

  /** The type in words for brackets, or null for the ordinary birth. */
  protected relationshipType(rel: PersonView['relationships'][number]): string | null {
    return rel.relationshipType === 'birth' ? null : label(rel.relationshipType);
  }
}

type Fact = PersonView['facts'][number];

/** One run of a fact's line: plain text, or a place's name that links to its page. */
interface LinePiece {
  text: string;
  placeId?: string;
}

/** One state fact and the dates it reads "as of"; each date links to the citation link behind it when there is one. */
interface StateLine {
  fact: Fact;
  asOf: AsOf[];
}

interface AsOf {
  text: string;
  sortDate: string | null;
  link?: Fact['citations'][number];
}

function compareSortText(x: string | null | undefined, y: string | null | undefined): number {
  if (x && y) {
    return x < y ? -1 : x > y ? 1 : 0;
  }
  return x ? -1 : y ? 1 : 0;
}

function compareSortDate(a: Fact, b: Fact): number {
  return compareSortText(a.date?.sortDate, b.date?.sortDate);
}

/** Facts by date, undated last; the sort is stable, so equal dates keep the order they came in. */
function byDate(facts: Fact[]): Fact[] {
  return [...facts].sort(compareSortDate);
}

interface FamilyGroup {
  heading: string;
  otherRole: 'parent' | 'child';
  rows: PersonView['relationships'];
}

/** Children with the same other parents; the heading is "With" and their names, the unrecorded line, or none. */
interface ChildGroup {
  heading: 'with' | 'unrecorded' | 'none';
  coParents: RelatedPersonView[];
  rows: PersonView['relationships'];
}

/** What a person is called on their page and in the header's trail: their first name as written. */
function personName(person: PersonView): string {
  return person.names[0]?.untrusted?.nameAsWritten ?? unnamedPersonName;
}
