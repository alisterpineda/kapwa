import { HttpClient, HttpErrorResponse, HttpEvent } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import {
  AssociationEdit,
  CitationChanges,
  CitationNameDetails,
  CitationSaveRequest,
  FactEdit,
  LivingPeopleSettingsView,
  MapSettingsView,
  MapsView,
  NewAssociation,
  NewCitedFact,
  NewCitedRelationship,
  NewHolding,
  NewExternalId,
  NewPerson,
  NewPersonName,
  NewPersonFact,
  NewRelative,
  PersonChoiceRequest,
  PersonMerge,
  PhotoFrameView,
  PlaceDetails,
  PossibleMatchEdit,
  RecordRef,
  RepositoryDetails,
  MemoDetails,
  MemoTarget,
  SavedCitation,
  SharedPasswordSave,
  SourceSave,
  UnsupportedChoice,
} from './models';
import type { StoredLayout } from '../home/widgets';
import { BrowserRefusal } from './preferences';
import { Role } from './session.service';
import { serverMessage } from './server-message';

/** What to say about a request that failed with no message from the server. */
export interface FailureWords {
  /** The server was reached and failed on its side. */
  serverFailed: string;
  /** Anything else. */
  otherwise: string;
}

const saveWords: FailureWords = {
  serverFailed: 'The server ran into a problem with this save. Try again, and if it keeps failing, check its logs.',
  otherwise: 'Could not save. Try again.',
};

/**
 * What to tell the user about a write that failed: the server's own message when it gave one, else what went wrong as
 * far as the browser can tell, whether the server could not be reached or failed on its side. A request that saves
 * nothing gives its own `words`, and one kept in this browser alone fails with words of its own.
 */
export function writeMessage(error: unknown, words = saveWords): string {
  if (error instanceof BrowserRefusal) {
    return error.message;
  }
  const message = serverMessage(error);
  if (message) {
    return message;
  }
  const status = error instanceof HttpErrorResponse ? error.status : null;
  if (status === 0 || status === 502 || status === 503 || status === 504) {
    return "Couldn't reach Kapwa's server. Check that it's running, then try again.";
  }
  if (status !== null && status >= 500) {
    return words.serverFailed;
  }
  return words.otherwise;
}

/** The header that sends a file with its own type, or none when the browser gave it none. */
function typeHeader(file: Blob): Record<string, string> {
  return file.type ? { 'Content-Type': file.type } : {};
}

/** The writes the app sends. The session's antiforgery token goes with each of them. */
@Injectable({ providedIn: 'root' })
export class EditService {
  private readonly http = inject(HttpClient);

  /** Sets the role of a user. An admin only; refused when it would leave no admin or while roles come from groups. */
  setUserRole(userId: string, role: Role): Observable<void> {
    return this.http.put<void>(`/api/admin/users/${userId}/role`, { role });
  }

  /** Sets who a user is in the tree, or with null that they are nobody. An admin only; the user sets the same with `setSelf`. */
  setUserPerson(userId: string, personId: string | null): Observable<void> {
    return this.http.put<void>(`/api/admin/users/${userId}/person`, { personId });
  }

  /** Turns public access on or off: whether anyone may read the tree without signing in. An admin only. */
  setPublicAccess(publicAccess: boolean): Observable<void> {
    return this.http.put<void>('/api/admin/access', { publicAccess });
  }

  /** Sets how living people show to the public and to guests, and how many years after a death a person counts as living. An admin only. */
  setLivingPeople(settings: LivingPeopleSettingsView): Observable<void> {
    return this.http.put<void>('/api/admin/access/living', settings);
  }

  /** Adds a shared password. An admin only; refused when another one has the same password. */
  createSharedPassword(save: SharedPasswordSave): Observable<{ id: string }> {
    return this.http.post<{ id: string }>('/api/admin/shared-passwords', save);
  }

  /** Changes a shared password. A new password ends the sessions opened with the old one. An admin only. */
  updateSharedPassword(id: string, save: SharedPasswordSave): Observable<void> {
    return this.http.put<void>(`/api/admin/shared-passwords/${id}`, save);
  }

  /** Deletes a shared password, which ends the sessions opened with it. An admin only. */
  deleteSharedPassword(id: string): Observable<void> {
    return this.http.delete<void>(`/api/admin/shared-passwords/${id}`);
  }

  /** Sets the site's name, or with null unsets it so the default shows. An admin only. */
  setSiteName(siteName: string | null): Observable<void> {
    return this.http.put<void>('/api/admin/system', { siteName });
  }

  /** Sets whose family the home page starts from, or with null nobody's. An admin only. */
  setStartingPerson(personId: string | null): Observable<void> {
    return this.http.put<void>('/api/admin/home', { personId });
  }

  /**
   * Sets whether pages show maps and the styles to draw them with, and answers how maps are drawn from now on. An admin
   * only; refused when on with no light style.
   */
  setMaps(settings: MapSettingsView): Observable<MapsView> {
    return this.http.put<MapsView>('/api/admin/system/maps', settings);
  }

  /**
   * Dismisses the issues as they were read; refused whole with `issue_changed` when the values behind one changed since.
   * This and the next two answer how many issues they acted on, passing over any that is no longer one.
   */
  dismissIssues(issues: { key: string; fingerprint: string }[]): Observable<{ count: number }> {
    return this.http.post<{ count: number }>('/api/issues/dismiss', { issues });
  }

  restoreIssues(keys: string[]): Observable<{ count: number }> {
    return this.http.post<{ count: number }>('/api/issues/restore', { keys });
  }

  /** Makes the record behind each issue private; refused whole when one of the records cannot be. */
  makeIssueRecordsPrivate(keys: string[]): Observable<{ count: number }> {
    return this.http.post<{ count: number }>('/api/issues/make-private', { keys });
  }

  /** Says which person in the tree the signed-in user is, or with null that they are none. */
  setSelf(personId: string | null): Observable<void> {
    return this.http.put<void>('/api/preferences/self', { personId });
  }

  /** Has the home page stop asking the signed-in user who they are. */
  closeHomeCard(): Observable<void> {
    return this.http.post<void>('/api/preferences/self/close-home-card', null);
  }

  /** Keeps how the signed-in user has arranged the home page, in place of what was kept before. */
  setHomeLayout(layout: StoredLayout): Observable<void> {
    return this.http.put<void>('/api/preferences/home', layout);
  }

  /** Says that the signed-in user opened the record. */
  openRecord({ type, id }: RecordRef): Observable<void> {
    return this.http.post<void>('/api/preferences/recent', { type, id });
  }

  /** Adds the record to the signed-in user's pins. Refused with `too_many_pins` when they have as many as there can be. */
  pinRecord({ type, id }: RecordRef): Observable<void> {
    return this.http.put<void>(`/api/preferences/pins/${type}/${id}`, null);
  }

  /** Takes the record out of the signed-in user's pins. */
  unpinRecord({ type, id }: RecordRef): Observable<void> {
    return this.http.delete<void>(`/api/preferences/pins/${type}/${id}`);
  }

  createPerson(person: NewPerson): Observable<{ id: string }> {
    return this.http.post<{ id: string }>('/api/persons', person);
  }

  createPlace(place: PlaceDetails): Observable<{ id: string }> {
    return this.http.post<{ id: string }>('/api/places', place);
  }

  /** Creates places one inside the next, top first, the first inside `parentPlaceId` or at the top; answers the last one's ID. */
  createPlacePath(names: string[], parentPlaceId: string | null): Observable<{ id: string }> {
    return this.http.post<{ id: string }>('/api/places/path', { names, parentPlaceId });
  }

  updatePlace(placeId: string, place: PlaceDetails): Observable<void> {
    return this.http.put<void>(`/api/places/${placeId}`, place);
  }

  deletePlace(placeId: string): Observable<void> {
    return this.http.delete<void>(`/api/places/${placeId}`);
  }

  /** Merges the place into another: its facts, places and names move, and it is removed. */
  mergePlace(placeId: string, intoPlaceId: string): Observable<void> {
    return this.http.post<void>(`/api/places/${placeId}/merge`, { intoPlaceId });
  }

  createRepository(repository: RepositoryDetails): Observable<{ id: string }> {
    return this.http.post<{ id: string }>('/api/repositories', repository);
  }

  updateRepository(repositoryId: string, repository: RepositoryDetails): Observable<void> {
    return this.http.put<void>(`/api/repositories/${repositoryId}`, repository);
  }

  deleteRepository(repositoryId: string): Observable<void> {
    return this.http.delete<void>(`/api/repositories/${repositoryId}`);
  }

  /** Creates a memo, linked to each record in `links`; its citations are numbered from 1 in the order given. */
  createMemo(memo: MemoDetails, links: MemoTarget[] = []): Observable<{ id: string }> {
    return this.http.post<{ id: string }>('/api/memos', { ...memo, links });
  }

  updateMemo(memoId: string, memo: MemoDetails): Observable<void> {
    return this.http.put<void>(`/api/memos/${memoId}`, memo);
  }

  deleteMemo(memoId: string): Observable<void> {
    return this.http.delete<void>(`/api/memos/${memoId}`);
  }

  /** Links a memo to each record given, in one request, and answers the links' IDs in the same order. */
  addMemoLinks(memoId: string, links: MemoTarget[]): Observable<{ ids: string[] }> {
    return this.http.post<{ ids: string[] }>(`/api/memos/${memoId}/links`, { links });
  }

  /** Removes one link from a memo, a link another memo holds to it included. */
  removeMemoLink(memoId: string, linkId: string): Observable<void> {
    return this.http.delete<void>(`/api/memos/${memoId}/links/${linkId}`);
  }

  /** Saves a new citation whole: its source, locators, names, facts and relationships, in one request. */
  saveNewCitation(save: CitationSaveRequest): Observable<SavedCitation> {
    return this.http.post<SavedCitation>('/api/citations', save);
  }

  /** Saves the changes to a stored citation whole, in one request. */
  saveCitation(citationId: string, save: CitationSaveRequest): Observable<void> {
    return this.http.put<void>(`/api/citations/${citationId}`, save);
  }

  /** Deletes a stored citation whole; its facts and relationships it alone supports stay uncited or go too. */
  deleteCitation(citationId: string, factsAndRelationships: UnsupportedChoice): Observable<void> {
    return this.http.delete<void>(`/api/citations/${citationId}`, { params: { factsAndRelationships } });
  }

  /** Sends a whole file as the request body, reporting upload progress as events; a holding says which of the source's holdings it came from. */
  uploadSourceFile(sourceId: string, file: File, holdingId: string | null): Observable<HttpEvent<{ id: string; created: boolean }>> {
    const params: Record<string, string> = { fileName: file.name };
    if (holdingId) {
      params['holdingId'] = holdingId;
    }
    return this.http.post<{ id: string; created: boolean }>(`/api/sources/${sourceId}/files`, file, {
      params,
      headers: typeHeader(file),
      reportUploadProgress: true,
      observe: 'events',
    });
  }

  /**
   * Sets the name, the notes and the holdings of one source file, replacing all three: a blank name takes back the name
   * it was uploaded under, and blank notes clear them. A citation image goes through updateCitationImage, which keeps its copy.
   */
  updateFile(mediaId: string, name: string, notes: string, holdingIds: string[]): Observable<void> {
    return this.http.put<void>(`/api/media/${mediaId}`, { name, notes, holdingIds });
  }

  /** Sets the name and the copy of one citation image; a null copy says none, and the name is kept as given. */
  updateCitationImage(mediaId: string, name: string | null, citationHoldingId: string | null): Observable<void> {
    return this.http.put<void>(`/api/media/${mediaId}`, { name, citationHoldingId });
  }

  /** Removes one stored file or image. */
  deleteMedia(mediaId: string): Observable<void> {
    return this.http.delete<void>(`/api/media/${mediaId}`);
  }

  /**
   * Sends the image itself as the request body, with its own type, and optional name or copy in the query string; the
   * server takes the citation's only copy when none is named, and names the image by its file name when no name is given.
   */
  uploadMedia(
    citationId: string,
    file: Blob,
    options?: { citationHoldingId?: string; name?: string | null },
  ): Observable<{ id: string; created: boolean }> {
    const params: Record<string, string> = {};
    if (options?.citationHoldingId) {
      params['citationHoldingId'] = options.citationHoldingId;
    }
    const name = options?.name?.trim();
    if (name) {
      params['name'] = name;
    }
    if (file instanceof File && file.name) {
      params['fileName'] = file.name;
    }
    return this.http.post<{ id: string; created: boolean }>(`/api/citations/${citationId}/media`, file, {
      params,
      headers: typeHeader(file),
    });
  }

  /**
   * Saves the person's framed photo, taken from a source file, a citation image or an original sent with it (kept on
   * `sourceId` or on a new source titled `sourceTitle`); answers the photo's key and the source holding the original.
   */
  savePhoto(
    personId: string,
    photo: Blob,
    frame: PhotoFrameView,
    from: { mediaId: string } | { citationImageId: string } | { original: File; sourceId?: string; sourceTitle?: string },
  ): Observable<{ key: string; sourceId: string | null }> {
    const form = new FormData();
    form.append('photo', photo, 'photo.jpg');
    if ('mediaId' in from) {
      form.append('fromMediaId', from.mediaId);
    } else if ('citationImageId' in from) {
      form.append('fromCitationImageId', from.citationImageId);
    } else {
      form.append('original', from.original, from.original.name);
      if (from.sourceId) {
        form.append('sourceId', from.sourceId);
      }
      if (from.sourceTitle) {
        form.append('sourceTitle', from.sourceTitle);
      }
    }
    // Numbers go as plain invariant text, never in the browser's locale.
    form.append('frameLeft', String(frame.left));
    form.append('frameTop', String(frame.top));
    form.append('frameWidth', String(frame.width));
    form.append('frameHeight', String(frame.height));
    return this.http.post<{ key: string; sourceId: string | null }>(`/api/persons/${personId}/photo`, form);
  }

  /** Removes the person's photo; the file or image it was taken from stays. */
  removePhoto(personId: string): Observable<void> {
    return this.http.delete<void>(`/api/persons/${personId}/photo`);
  }

  createSource(source: SourceSave): Observable<{ id: string }> {
    return this.http.post<{ id: string }>('/api/sources', source);
  }

  updateSource(sourceId: string, source: SourceSave): Observable<void> {
    return this.http.put<void>(`/api/sources/${sourceId}`, source);
  }

  /** Deletes a source with its holdings; the server refuses one that has a citation or a file. */
  deleteSource(sourceId: string): Observable<void> {
    return this.http.delete<void>(`/api/sources/${sourceId}`);
  }

  /** Adds a holding to the source; a repository name that is not stored yet makes the repository. */
  addHolding(sourceId: string, holding: NewHolding): Observable<{ id: string }> {
    return this.http.post<{ id: string }>(`/api/sources/${sourceId}/holdings`, holding);
  }

  /** Saves a stored holding's note and link. */
  updateHolding(holdingId: string, holding: { note: string | null; url: string | null }): Observable<void> {
    return this.http.put<void>(`/api/holdings/${holdingId}`, holding);
  }

  /** Removes a holding; the source's files stay and only lose it from their lists. */
  removeHolding(holdingId: string): Observable<void> {
    return this.http.delete<void>(`/api/holdings/${holdingId}`);
  }

  addCitationName(
    citationId: string,
    name: CitationNameDetails & Partial<PersonChoiceRequest>,
  ): Observable<{ id: string; personId: string | null }> {
    return this.http.post<{ id: string; personId: string | null }>(`/api/citations/${citationId}/names`, name);
  }

  updateCitationName(citationNameId: string, name: CitationNameDetails): Observable<void> {
    return this.http.put<void>(`/api/citation-names/${citationNameId}`, name);
  }

  deleteCitationName(citationNameId: string): Observable<void> {
    return this.http.delete<void>(`/api/citation-names/${citationNameId}`);
  }

  linkCitationName(citationNameId: string, person: PersonChoiceRequest): Observable<{ personId: string }> {
    return this.http.put<{ personId: string }>(`/api/citation-names/${citationNameId}/person`, person);
  }

  unlinkCitationName(citationNameId: string): Observable<void> {
    return this.http.delete<void>(`/api/citation-names/${citationNameId}/person`);
  }

  updatePerson(personId: string, details: { sex: string; notes: string | null }): Observable<void> {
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

  addExternalId(personId: string, externalId: NewExternalId): Observable<{ id: string }> {
    return this.http.post<{ id: string }>(`/api/persons/${personId}/external-ids`, externalId);
  }

  updateExternalId(externalIdId: string, externalId: NewExternalId): Observable<void> {
    return this.http.put<void>(`/api/external-ids/${externalIdId}`, externalId);
  }

  deleteExternalId(externalIdId: string): Observable<void> {
    return this.http.delete<void>(`/api/external-ids/${externalIdId}`);
  }

  orderPersonNames(personId: string, nameIds: string[]): Observable<void> {
    return this.http.put<void>(`/api/persons/${personId}/name-order`, { nameIds });
  }

  orderPersonFacts(personId: string, factIds: string[]): Observable<void> {
    return this.http.put<void>(`/api/persons/${personId}/fact-order`, { factIds });
  }

  deletePerson(personId: string): Observable<void> {
    return this.http.delete<void>(`/api/persons/${personId}`);
  }

  /** Folds the person into another: what is on them moves there, and they are removed. */
  mergePerson(personId: string, body: PersonMerge): Observable<void> {
    return this.http.post<void>(`/api/persons/${personId}/merge`, body);
  }

  addRelative(personId: string, relative: NewRelative): Observable<{ relationshipId: string | null; factId: string | null; personId: string }> {
    return this.http.post<{ relationshipId: string | null; factId: string | null; personId: string }>(`/api/persons/${personId}/relatives`, relative);
  }

  addPersonFact(personId: string, fact: NewPersonFact): Observable<{ factId: string; citationLinkIds: string[] }> {
    return this.http.post<{ factId: string; citationLinkIds: string[] }>(`/api/persons/${personId}/facts`, fact);
  }

  updateFact(factId: string, fact: FactEdit): Observable<void> {
    return this.http.put<void>(`/api/facts/${factId}`, fact);
  }

  deleteFact(factId: string): Observable<void> {
    return this.http.delete<void>(`/api/facts/${factId}`);
  }

  /** Saves a relationship, with the changes to its citation links when given. */
  updateRelationship(
    relationshipId: string,
    relationship: { relationshipType: string; status: string | null; notes: string | null } & Partial<CitationChanges>,
  ): Observable<void> {
    return this.http.put<void>(`/api/relationships/${relationshipId}`, relationship);
  }

  deleteRelationship(relationshipId: string): Observable<void> {
    return this.http.delete<void>(`/api/relationships/${relationshipId}`);
  }

  /** Records an association that the person given held towards `association.toPersonId`. */
  addAssociation(fromPersonId: string, association: NewAssociation): Observable<{ id: string }> {
    return this.http.post<{ id: string }>(`/api/persons/${fromPersonId}/associations`, association);
  }

  updateAssociation(associationId: string, association: AssociationEdit): Observable<void> {
    return this.http.put<void>(`/api/associations/${associationId}`, association);
  }

  deleteAssociation(associationId: string): Observable<void> {
    return this.http.delete<void>(`/api/associations/${associationId}`);
  }

  /** Records that the person given may be the same as another. */
  addPossibleMatch(personId: string, match: { otherPersonId: string } & PossibleMatchEdit): Observable<{ id: string }> {
    return this.http.post<{ id: string }>(`/api/persons/${personId}/possible-matches`, match);
  }

  updatePossibleMatch(possibleMatchId: string, match: PossibleMatchEdit): Observable<void> {
    return this.http.put<void>(`/api/possible-matches/${possibleMatchId}`, match);
  }

  deletePossibleMatch(possibleMatchId: string): Observable<void> {
    return this.http.delete<void>(`/api/possible-matches/${possibleMatchId}`);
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

  deleteCitationLink(linkId: string): Observable<void> {
    return this.http.delete<void>(`/api/citation-links/${linkId}`);
  }
}
