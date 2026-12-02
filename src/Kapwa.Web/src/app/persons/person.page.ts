import { NgTemplateOutlet } from '@angular/common';
import { Component, inject } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { HlmBadge } from '@spartan-ng/helm/badge';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmCardImports } from '@spartan-ng/helm/card';
import { ApiService } from '../core/api.service';
import { PersonView } from '../core/models';
import { formatDate, sameText } from '../core/dates';
import { kinWord, label, livingLabel, sexLabel, unnamedPersonName } from '../core/labels';
import { loadByRoute, namePageWhenLoaded, readyValue, scrollToFragmentWhenReady } from '../core/route-load';
import { LoadFailed } from '../core/load-failed';
import { RecordRef } from '../core/record-ref';
import { CitationList } from './citation-list';

@Component({
  imports: [NgTemplateOutlet, LoadFailed, RouterLink, RecordRef, CitationList, HlmBadge, HlmButton, HlmCardImports],
  templateUrl: './person.page.html',
})
export class PersonPage {
  private readonly api = inject(ApiService);
  private readonly params = toSignal(inject(ActivatedRoute).paramMap);

  protected readonly treeId = () => this.params()?.get('treeId') ?? '';
  protected readonly state = loadByRoute((params) =>
    this.api.person(params.get('treeId') ?? '', params.get('personId') ?? ''),
  );
  protected readonly readyPerson = readyValue(this.state);

  protected readonly personName = personName;
  protected readonly kinWord = kinWord;
  protected readonly label = label;
  protected readonly sexLabel = sexLabel;
  protected readonly livingLabel = livingLabel;

  constructor() {
    scrollToFragmentWhenReady(this.state);
    namePageWhenLoaded(this.state, 'personId', personName);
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

  /** States ordered by type label then earliest date; dated states of one type, value and place fold into one row. */
  protected stateRows(person: PersonView): StateRow[] {
    const rows: StateRow[] = [];
    for (const fact of person.facts.filter((f) => f.kind === 'state')) {
      const dated = this.factDate(fact) !== null;
      const into = dated ? rows.find((r) => r.dated && this.sameState(r.facts[0], fact)) : undefined;
      if (into) {
        into.facts.push(fact);
      } else {
        rows.push({ facts: [fact], dated, folded: false });
      }
    }
    for (const row of rows) {
      row.facts = byDate(row.facts);
      row.folded = row.facts.length > 1;
    }
    return rows.sort(
      (a, b) => label(a.facts[0].type).localeCompare(label(b.facts[0].type)) || compareSortDate(a.facts[0], b.facts[0]),
    );
  }

  private sameState(a: Fact, b: Fact): boolean {
    if (a.type !== b.type || !sameText(a.untrusted.value ?? '', b.untrusted.value ?? '')) {
      return false;
    }
    if (a.place && b.place) {
      return a.place.id === b.place.id;
    }
    return sameText(this.factPlace(a) ?? '', this.factPlace(b) ?? '');
  }

  protected eventLine(fact: Fact): string {
    const parts = [this.factDate(fact), this.factPlace(fact), fact.untrusted.value].filter((p): p is string => !!p);
    return parts.length > 0 ? `${label(fact.type)}: ${parts.join(', ')}` : label(fact.type);
  }

  /** The line up to "as of": the type, then the value and the place as the row's first fact writes them. */
  protected stateHead(row: StateRow): string {
    const fact = row.facts[0];
    const value = fact.untrusted.value;
    const shown = fact.type === 'marital_status' && value ? label(value) : value;
    const body = [shown, this.factPlace(fact)].filter((p): p is string => !!p).join(', ');
    return body ? `${label(fact.type)}: ${body}` : label(fact.type);
  }

  protected otherParticipants(fact: Fact, personId: string): Fact['participants'] {
    return fact.type === 'marriage' ? fact.participants.filter((p) => p.personId !== personId) : [];
  }

  protected ownRole(fact: Fact, personId: string): string | null {
    return fact.participants.find((p) => p.personId === personId)?.untrusted.roleAsWritten ?? null;
  }

  /** Family rows by the viewed person's own role; otherRole is the role the other person has. */
  protected familyGroups(person: PersonView): FamilyGroup[] {
    const groups: FamilyGroup[] = [
      { heading: 'Parents', otherRole: 'parent', rows: person.relationships.filter((r) => r.role === 'child') },
      { heading: 'Spouses', otherRole: 'spouse', rows: person.relationships.filter((r) => r.role === 'spouse') },
      { heading: 'Children', otherRole: 'child', rows: person.relationships.filter((r) => r.role === 'parent') },
    ];
    return groups.filter((g) => g.rows.length > 0);
  }

  /** The type in words for brackets, or null for the ordinary birth or marriage. */
  protected relationshipType(rel: PersonView['relationships'][number]): string | null {
    const ordinary = rel.kind === 'couple' ? 'marriage' : 'birth';
    return rel.relationshipType === ordinary ? null : label(rel.relationshipType);
  }
}

type Fact = PersonView['facts'][number];

interface StateRow {
  facts: Fact[];
  dated: boolean;
  folded: boolean;
}

function compareSortDate(a: Fact, b: Fact): number {
  const x = a.date?.sortDate;
  const y = b.date?.sortDate;
  if (x && y) {
    return x < y ? -1 : x > y ? 1 : 0;
  }
  return x ? -1 : y ? 1 : 0;
}

/** Facts by date, undated last; the sort is stable, so equal dates keep the order they came in. */
function byDate(facts: Fact[]): Fact[] {
  return [...facts].sort(compareSortDate);
}

interface FamilyGroup {
  heading: string;
  otherRole: 'parent' | 'child' | 'spouse';
  rows: PersonView['relationships'];
}

/** What a person is called on their page and in the header's trail: their first name as written. */
function personName(person: PersonView): string {
  return person.names[0]?.untrusted?.nameAsWritten ?? unnamedPersonName;
}
