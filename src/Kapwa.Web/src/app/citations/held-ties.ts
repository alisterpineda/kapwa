import { Injectable, computed, inject, signal, untracked } from '@angular/core';
import { RelationshipView } from '../core/models';
import { CitationForm, FamilyLine, NameRow, familyChild, familyParents, linkedPersonId, withTiesLinked } from './citation-form';
import { CitationPersons } from './citation-persons';

/**
 * What the tree already holds of the parents and children written on the citation, and the lines waiting to be told. A
 * line done with has the parents the tree holds moved to lines that link them, once the reads that say so arrive.
 */
@Injectable()
export class HeldTies {
  private readonly persons = inject(CitationPersons);
  /** The keys of the family lines whose boxes were closed with Done and whose reads are still awaited. */
  private readonly awaiting = signal<ReadonlySet<number>>(new Set());

  readonly waiting = computed(() => this.awaiting().size > 0);

  /** Waits for what the tree holds of the line, which the user is done with. */
  wait(key: number): void {
    this.awaiting.update((keys) => new Set([...keys, key]));
  }

  /** Waits no longer for these lines. */
  stop(keys: number[]): void {
    const awaiting = untracked(this.awaiting);
    if (keys.some((key) => awaiting.has(key))) {
      this.awaiting.set(new Set([...awaiting].filter((key) => !keys.includes(key))));
    }
  }

  /** The stored type when the tree already holds every parent the line names as the child's, else null. */
  storedType(names: NameRow[], line: FamilyLine): string | null {
    const child = familyChild(line, names);
    const parents = familyParents(line, names);
    if (child === -1 || parents.length === 0) {
      return null;
    }
    const types = parents.map((parent) => this.between(names, child, parent)?.relationshipType);
    return types.every((type) => type !== undefined) ? types[0]! : null;
  }

  /**
   * The form's family lines with the parents the tree holds moved off each awaited line whose reads have all arrived, or
   * null when that moves none. Those lines are awaited no longer.
   */
  settle(form: CitationForm): FamilyLine[] | null {
    let linked = form;
    const settled: number[] = [];
    for (const key of this.awaiting()) {
      const line = form.families.find((l) => l.key === key && l.existingRelationshipId === null);
      const child = line ? familyChild(line, form.names) : -1;
      const parents = line && child !== -1 ? familyParents(line, form.names) : [];
      if (parents.map((parent) => this.between(form.names, child, parent)).includes(undefined)) {
        continue;
      }
      settled.push(key);
      linked = withTiesLinked(linked, key, (c, p) => this.between(form.names, c, p) ?? null);
    }
    this.stop(settled);
    return linked === form ? null : linked.families;
  }

  /** The relationship the tree holds between two rows' people: null when none, undefined while its read is awaited. */
  private between(names: NameRow[], childKey: number, parentKey: number): RelationshipView | null | undefined {
    const child = linkedPersonId(names, childKey);
    const parent = linkedPersonId(names, parentKey);
    return child === null || parent === null ? null : this.persons.tie(child, parent);
  }
}
