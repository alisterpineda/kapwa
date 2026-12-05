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
import { kinWord, label, unnamedPersonName } from '../core/labels';
import { loadByRoute, namePageWhenLoaded, readyValue, scrollToFragmentWhenReady } from '../core/route-load';
import { LoadFailed } from '../core/load-failed';
import { RecordRef } from '../core/record-ref';
import { ConfirmContext } from '../edit/confirm-dialog';
import { confirmThen, openEditDialog } from '../edit/open-dialog';
import { FactDialog, factContext } from '../edit/fact-dialog';
import { RelationshipDialog, relationshipContext } from '../edit/relationship-dialog';
import { PersonDetailsDialog } from './person-details-dialog';
import { PersonHeader } from './person-header';
import { CitationList } from './citation-list';
import { LifeList } from './life-list';
import { compareSortText, isOwnFact, otherParticipants } from './person-lines';
import { PersonNameDialog } from './person-name-dialog';
import { RelativeDialog } from './relative-dialog';

@Component({
  imports: [NgTemplateOutlet, LoadFailed, RouterLink, RecordRef, CitationList, HlmAlert, HlmBadge, HlmButton, HlmCardImports, HlmDropdownMenuImports, RowMenu, PersonHeader, LifeList],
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
    this.sendOrder(this.edits.orderPersonNames(person.id, ids));
  }

  /** Puts a fact first among the person's own facts of its type, the others after it in their current order. */
  protected makeFactPreferred(person: PersonView, fact: Fact): void {
    const others = person.facts.filter((f) => f.type === fact.type && f.id !== fact.id && isOwnFact(person, f));
    this.sendOrder(this.edits.orderPersonFacts(person.id, [fact.id, ...others.map((f) => f.id)]));
  }

  /** Sends a new order, reloading the page when it is taken and showing the server's message when it is refused. */
  private sendOrder(request: Observable<void>): void {
    this.actionMessage.set(null);
    request.subscribe({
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

  protected editRelationship(rel: PersonView['relationships'][number]): void {
    this.open(RelationshipDialog, relationshipContext(rel));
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
    const marriages = person.facts
      .filter((f) => f.type === 'marriage')
      .sort((a, b) => compareSortText(a.date?.sortDate, b.date?.sortDate));
    for (const fact of marriages) {
      for (const other of otherParticipants(fact, person.id)) {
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
