import { Injectable, Signal, WritableSignal, inject, signal } from '@angular/core';
import { ApiService } from '../core/api.service';
import { PersonView, RelationshipView } from '../core/models';
import { Loaded, failedLoad } from '../core/route-load';

/** The people of the tree the citation screen has looked at: each is fetched once and every asker gets the same answer. */
@Injectable()
export class CitationPersons {
  private readonly api = inject(ApiService);
  private readonly reads = new Map<string, WritableSignal<Loaded<PersonView>>>();
  /** Counts the times the reads were dropped, so that whoever shows one asks again. */
  private readonly dropped = signal(0);

  /** The person's read: loading until it arrives, then the person or why there is none. Asking starts the fetch the first time. */
  read(personId: string): Signal<Loaded<PersonView>> {
    this.dropped();
    let read = this.reads.get(personId);
    if (!read) {
      read = signal<Loaded<PersonView>>({ status: 'loading' });
      this.reads.set(personId, read);
      this.fetch(personId, read);
    }
    return read.asReadonly();
  }

  /**
   * The parent-child relationship the tree holds between the two, or null when it holds none: from the child's read, else
   * the parent's, and null when neither could be had. Undefined while the read it would come from is awaited.
   */
  tie(childId: string, parentId: string): RelationshipView | null | undefined {
    for (const [own, other, role] of [
      [childId, parentId, 'child'],
      [parentId, childId, 'parent'],
    ]) {
      const read = this.read(own)();
      if (read.status === 'loading') {
        return undefined;
      }
      if (read.status === 'ready') {
        return read.value.relationships.find((r) => r.role === role && r.otherPerson.personId === other) ?? null;
      }
    }
    return null;
  }

  /** Fetches the person again, after a read that failed. */
  retry(personId: string): void {
    const read = this.reads.get(personId);
    if (read) {
      read.set({ status: 'loading' });
      this.fetch(personId, read);
    }
  }

  /** Drops every read, so the next asker fetches the person as the tree holds them now. */
  forget(): void {
    this.reads.clear();
    this.dropped.update((n) => n + 1);
  }

  private fetch(personId: string, held: WritableSignal<Loaded<PersonView>>): void {
    this.api.person(personId).subscribe({
      next: (value) => held.set({ status: 'ready', value }),
      error: (error: unknown) => held.set(failedLoad(error)),
    });
  }
}
