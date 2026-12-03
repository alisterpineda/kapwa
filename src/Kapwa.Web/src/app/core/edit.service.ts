import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { NewPerson, NewPersonName } from './models';
import { serverMessage } from './server-message';

/** What to tell the user about a write that failed: the server's own message when it gave one. */
export function writeMessage(error: unknown): string {
  return serverMessage(error) ?? 'Could not save. Try again.';
}

/** The writes the app sends. The session's antiforgery token goes with each of them. */
@Injectable({ providedIn: 'root' })
export class EditService {
  private readonly http = inject(HttpClient);

  createPerson(person: NewPerson): Observable<{ id: string }> {
    return this.http.post<{ id: string }>('/api/persons', person);
  }

  updatePerson(personId: string, details: { sex: string; livingStatus: string }): Observable<void> {
    return this.http.put<void>(`/api/persons/${personId}`, details);
  }

  addPersonName(personId: string, name: NewPersonName): Observable<{ id: string }> {
    return this.http.post<{ id: string }>(`/api/persons/${personId}/names`, name);
  }

  updatePersonName(nameId: string, name: NewPersonName): Observable<void> {
    return this.http.put<void>(`/api/person-names/${nameId}`, name);
  }

  deletePersonName(nameId: string): Observable<void> {
    return this.http.delete<void>(`/api/person-names/${nameId}`);
  }

  orderPersonNames(personId: string, nameIds: string[]): Observable<void> {
    return this.http.put<void>(`/api/persons/${personId}/name-order`, { nameIds });
  }

  deletePerson(personId: string): Observable<void> {
    return this.http.delete<void>(`/api/persons/${personId}`);
  }
}
