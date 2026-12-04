import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import {
  CitationEdit,
  EntryNameDetails,
  EntrySaveRequest,
  FactEdit,
  NewCitationRequest,
  NewCitedFact,
  NewCitedRelationship,
  NewPerson,
  NewPersonName,
  NewRelative,
  PersonChoiceRequest,
  PlaceDetails,
  SavedEntry,
  SourceDetails,
  UnsupportedChoice,
} from './models';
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

  createPlace(place: PlaceDetails): Observable<{ id: string }> {
    return this.http.post<{ id: string }>('/api/places', place);
  }

  updatePlace(placeId: string, place: PlaceDetails): Observable<void> {
    return this.http.put<void>(`/api/places/${placeId}`, place);
  }

  createCitation(entry: NewCitationRequest): Observable<{ id: string; sourceId: string }> {
    return this.http.post<{ id: string; sourceId: string }>('/api/citations', entry);
  }

  /** Saves a new entry whole: its source, locators, names, facts and relationships, in one request. */
  saveNewEntry(entry: EntrySaveRequest): Observable<SavedEntry> {
    return this.http.post<SavedEntry>('/api/entries', entry);
  }

  /** Saves the changes to a stored entry whole, in one request. */
  saveEntry(citationId: string, entry: EntrySaveRequest): Observable<void> {
    return this.http.put<void>(`/api/entries/${citationId}`, entry);
  }

  /** Deletes a stored entry whole; its facts and relationships it alone supports stay uncited or go too. */
  deleteEntry(citationId: string, conclusions: UnsupportedChoice): Observable<void> {
    return this.http.delete<void>(`/api/entries/${citationId}`, { params: { conclusions } });
  }

  /** Sends the image itself as the request body, with its own type, and the caption in the query string. */
  uploadMedia(citationId: string, file: Blob, caption?: string): Observable<{ id: string; created: boolean }> {
    return this.http.post<{ id: string; created: boolean }>(`/api/citations/${citationId}/media`, file, {
      params: caption ? { caption } : {},
      headers: file.type ? { 'Content-Type': file.type } : {},
    });
  }

  updateCitation(citationId: string, fields: CitationEdit): Observable<void> {
    return this.http.put<void>(`/api/citations/${citationId}`, fields);
  }

  updateSource(sourceId: string, source: SourceDetails): Observable<void> {
    return this.http.put<void>(`/api/sources/${sourceId}`, source);
  }

  addEntryName(
    citationId: string,
    name: EntryNameDetails & Partial<PersonChoiceRequest>,
  ): Observable<{ id: string; personId: string | null }> {
    return this.http.post<{ id: string; personId: string | null }>(`/api/citations/${citationId}/names`, name);
  }

  updateEntryName(entryNameId: string, name: EntryNameDetails): Observable<void> {
    return this.http.put<void>(`/api/citation-names/${entryNameId}`, name);
  }

  deleteEntryName(entryNameId: string): Observable<void> {
    return this.http.delete<void>(`/api/citation-names/${entryNameId}`);
  }

  linkEntryName(entryNameId: string, person: PersonChoiceRequest): Observable<{ personId: string }> {
    return this.http.put<{ personId: string }>(`/api/citation-names/${entryNameId}/person`, person);
  }

  unlinkEntryName(entryNameId: string): Observable<void> {
    return this.http.delete<void>(`/api/citation-names/${entryNameId}/person`);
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

  addRelative(personId: string, relative: NewRelative): Observable<{ relationshipId: string; personId: string }> {
    return this.http.post<{ relationshipId: string; personId: string }>(`/api/persons/${personId}/relatives`, relative);
  }

  updateFact(factId: string, fact: FactEdit): Observable<void> {
    return this.http.put<void>(`/api/facts/${factId}`, fact);
  }

  deleteFact(factId: string): Observable<void> {
    return this.http.delete<void>(`/api/facts/${factId}`);
  }

  updateRelationship(relationshipId: string, relationship: { relationshipType: string; status: string | null }): Observable<void> {
    return this.http.put<void>(`/api/relationships/${relationshipId}`, relationship);
  }

  deleteRelationship(relationshipId: string): Observable<void> {
    return this.http.delete<void>(`/api/relationships/${relationshipId}`);
  }

  addCitedFact(citationId: string, fact: NewCitedFact): Observable<{ factId: string; citationLinkId: string; created: boolean }> {
    return this.http.post<{ factId: string; citationLinkId: string; created: boolean }>(`/api/citations/${citationId}/facts`, fact);
  }

  addCitedRelationship(
    citationId: string,
    relationship: NewCitedRelationship,
  ): Observable<{ relationshipId: string; citationLinkId: string; created: boolean }> {
    return this.http.post<{ relationshipId: string; citationLinkId: string; created: boolean }>(
      `/api/citations/${citationId}/relationships`,
      relationship,
    );
  }

  updateCitationLink(linkId: string, link: { quote: string | null; note: string | null }): Observable<void> {
    return this.http.put<void>(`/api/citation-links/${linkId}`, link);
  }

  deleteCitationLink(linkId: string): Observable<void> {
    return this.http.delete<void>(`/api/citation-links/${linkId}`);
  }
}
