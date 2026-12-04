import { Injectable, Signal, inject, signal } from '@angular/core';
import { ApiService } from '../core/api.service';
import { PersonView } from '../core/models';

/** The people of the tree the citation screen has looked at: each is fetched once and every asker gets the same answer. */
@Injectable()
export class CitationPersons {
  private readonly api = inject(ApiService);
  private readonly reads = new Map<string, ReturnType<typeof signal<PersonView | null>>>();

  /** The person's read, null until it arrives (and when it fails). Asking starts the fetch the first time. */
  read(personId: string): Signal<PersonView | null> {
    let read = this.reads.get(personId);
    if (!read) {
      read = signal<PersonView | null>(null);
      this.reads.set(personId, read);
      const held = read;
      this.api
        .person(personId)
        .subscribe({ next: (person) => held.set(person), error: () => held.set(null) });
    }
    return read.asReadonly();
  }

  /** Drops every read, so the next asker fetches the person as the tree holds them now. */
  forget(): void {
    this.reads.clear();
  }
}
