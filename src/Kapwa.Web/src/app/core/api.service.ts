import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, shareReplay } from 'rxjs';
import { AccessView, AdminAccessView, AdminHomeView, AdminSystemView, AskedRecordView, ChangeView, CitationListResult, CitationTableResult, CitationView, DescendantsView, FileTableResult, HomeDayView, HomeFamilyView, Language, ListOptionsResult, NamedRecordView, OpenedRecordView, PedigreeView, PersonListResult, PersonMapResult, PersonMergePreview, PersonView, PhotoChoicesResult, PlacePageView, PlaceFactsResult, PlaceMapResult, PlacePathMatches, PlaceTableResult, PreferencesView, RecordRef, RepositoryPageView, RepositoryTableResult, IssueCounts, IssueListResult, KinshipView, MemoTableResult, MemoView, SearchAllResult, SearchResult, SharedPasswordView, SiteView, SourcePageView, SourceTableResult, SurnameOptionsResult, TreeSiblingsView, UserTableResult } from './models';
import type { StoredLayout } from '../home/widgets';

/** The address of a file's small thumbnail, a WebP the server makes for a JPEG, PNG or WebP image. */
export function thumbnailUrl(mediaId: string): string {
  return `/api/media/${mediaId}/thumbnail/small`;
}

/** The address an image is loaded from; the browser fetches it itself, with the session cookie. */
export function mediaUrl(mediaId: string): string {
  return `/api/media/${mediaId}`;
}

/** The address a person's photo is loaded from; the key changes with each photo, so an old one is never shown again. */
export function photoUrl(personId: string, key: string): string {
  return `/api/persons/${personId}/photo/${key}`;
}

@Injectable({ providedIn: 'root' })
export class ApiService {
  private readonly http = inject(HttpClient);
  private languageList: Observable<Language[]> | undefined;

  /** Every language a translation can be written in; asked once, then shared. */
  languages(): Observable<Language[]> {
    return (this.languageList ??= this.http.get<Language[]>('/api/languages').pipe(shareReplay(1)));
  }

  /** The bytes of one stored file, for a preview the page draws itself. */
  mediaBytes(mediaId: string): Observable<ArrayBuffer> {
    return this.http.get(mediaUrl(mediaId), { responseType: 'arraybuffer' });
  }

  person(personId: string): Observable<PersonView> {
    return this.http.get<PersonView>(`/api/persons/${personId}`);
  }

  /** The person's facts that can be drawn on a map. */
  personMap(personId: string): Observable<PersonMapResult> {
    return this.http.get<PersonMapResult>(`/api/persons/${personId}/map`);
  }

  /** How the other person is related to the person. */
  kinship(personId: string, otherPersonId: string): Observable<KinshipView> {
    return this.http.get<KinshipView>(`/api/persons/${personId}/kinship`, { params: { to: otherPersonId } });
  }

  /** What merging the person into the other would do; nothing is written. */
  mergePreview(personId: string, intoPersonId: string): Observable<PersonMergePreview> {
    return this.http.get<PersonMergePreview>(`/api/persons/${personId}/merge-preview`, { params: { into: intoPersonId } });
  }

  /** The files and citation images a photo can be taken from: `q` searches them, `sha256` finds one set of bytes. */
  photoChoices(personId: string, options: { q?: string; sha256?: string; limit?: number } = {}): Observable<PhotoChoicesResult> {
    const params: Record<string, string | number> = {};
    if (options.q) {
      params['q'] = options.q;
    }
    if (options.sha256) {
      params['sha256'] = options.sha256;
    }
    if (options.limit !== undefined) {
      params['limit'] = options.limit;
    }
    return this.http.get<PhotoChoicesResult>(`/api/persons/${personId}/photo-choices`, { params });
  }

  pedigree(personId: string, generations?: number): Observable<PedigreeView> {
    const query = generations === undefined ? '' : `?generations=${generations}`;
    return this.http.get<PedigreeView>(`/api/persons/${personId}/pedigree${query}`);
  }

  descendants(personId: string, generations?: number): Observable<DescendantsView> {
    const query = generations === undefined ? '' : `?generations=${generations}`;
    return this.http.get<DescendantsView>(`/api/persons/${personId}/descendants${query}`);
  }

  /** The person with their siblings in the tree: the other people it draws the same parents for. */
  treeSiblings(personId: string): Observable<TreeSiblingsView> {
    return this.http.get<TreeSiblingsView>(`/api/persons/${personId}/tree-siblings`);
  }

  citation(citationId: string): Observable<CitationView> {
    return this.http.get<CitationView>(`/api/citations/${citationId}`);
  }

  source(sourceId: string): Observable<SourcePageView> {
    return this.http.get<SourcePageView>(`/api/sources/${sourceId}`);
  }

  repository(repositoryId: string): Observable<RepositoryPageView> {
    return this.http.get<RepositoryPageView>(`/api/repositories/${repositoryId}`);
  }

  memo(memoId: string): Observable<MemoView> {
    return this.http.get<MemoView>(`/api/memos/${memoId}`);
  }

  place(placeId: string): Observable<PlacePageView> {
    return this.http.get<PlacePageView>(`/api/places/${placeId}`);
  }

  /** The ways a typed place path, such as "Tinago, Maribojoc, Bohol", reads against the places in the tree. */
  matchPlacePath(q: string): Observable<PlacePathMatches> {
    return this.http.get<PlacePathMatches>(`/api/places/match`, { params: { q } });
  }

  /** What one text finds in every kind, `limit` hits at most in each. */
  searchAll(q: string, limit: number): Observable<SearchAllResult> {
    return this.http.get<SearchAllResult>(`/api/search/all`, { params: { q, limit } });
  }

  /**
   * Searches persons unless `kind` says `place`, `source`, `repository` or `file`; the kind is sent only when it is
   * given, and `limit` only when it is given.
   */
  search(q: string, kind?: string, limit?: number): Observable<SearchResult> {
    const params: Record<string, string | number> = kind ? { q, kind } : { q };
    if (limit !== undefined) {
      params['limit'] = limit;
    }
    return this.http.get<SearchResult>(`/api/search`, { params });
  }

  /**
   * The newest citations, or with `q` the newest citations whose source title or one of whose names contains it; with
   * `personId`, only those with a name linked to that person.
   */
  citations(q: string | null, limit: number, personId?: string): Observable<CitationListResult> {
    const params: Record<string, string | number> = q === null ? { limit } : { q, limit };
    if (personId !== undefined) {
      params['personId'] = personId;
    }
    return this.http.get<CitationListResult>(`/api/citations`, { params });
  }

  /** One page of the citations list, searched, filtered and sorted as the parameters say. */
  listCitations(params: Record<string, string | string[]>): Observable<CitationTableResult> {
    return this.http.get<CitationTableResult>('/api/citations/list', { params });
  }

  /** The sources a source filter on the citations list can pick from, under the list's other filters, narrowed by `find`. */
  citationSources(params: Record<string, string | string[]>): Observable<ListOptionsResult> {
    return this.http.get<ListOptionsResult>('/api/citations/list/sources', { params });
  }

  /** The repositories a repository filter on the citations list can pick from, under the list's other filters, narrowed by `find`. */
  citationRepositories(params: Record<string, string | string[]>): Observable<ListOptionsResult> {
    return this.http.get<ListOptionsResult>('/api/citations/list/repositories', { params });
  }

  /** One page of the places list. */
  listPlaces(params: Record<string, string | string[]>): Observable<PlaceTableResult> {
    return this.http.get<PlaceTableResult>('/api/places/list', { params });
  }

  /** One page of the facts at a place; `params` are those of the endpoint, none of them required. */
  placeFacts(placeId: string, params: Record<string, string | string[]>): Observable<PlaceFactsResult> {
    return this.http.get<PlaceFactsResult>(`/api/places/${placeId}/facts`, { params });
  }

  /** Parent places offered by the places list's In filter. */
  placeParents(params: Record<string, string | string[]>): Observable<ListOptionsResult> {
    return this.http.get<ListOptionsResult>('/api/places/list/parents', { params });
  }

  /** The places to draw on the map of all places; `params` are the filters, none of them required. */
  placesMap(params: Record<string, string | string[]>): Observable<PlaceMapResult> {
    return this.http.get<PlaceMapResult>('/api/places/map', { params });
  }

  /** One page of the sources list. */
  listSources(params: Record<string, string | string[]>): Observable<SourceTableResult> {
    return this.http.get<SourceTableResult>('/api/sources/list', { params });
  }

  /** Repositories offered by the sources list's Repository filter. */
  sourceRepositories(params: Record<string, string | string[]>): Observable<ListOptionsResult> {
    return this.http.get<ListOptionsResult>('/api/sources/list/repositories', { params });
  }

  /** One page of the repositories list. */
  listRepositories(params: Record<string, string | string[]>): Observable<RepositoryTableResult> {
    return this.http.get<RepositoryTableResult>('/api/repositories/list', { params });
  }

  /** One page of the memos list. */
  listMemos(params: Record<string, string | string[]>): Observable<MemoTableResult> {
    return this.http.get<MemoTableResult>('/api/memos/list', { params });
  }

  issueCounts(): Observable<IssueCounts> {
    return this.http.get<IssueCounts>('/api/issues/counts');
  }

  /** One page of the issues, open ones unless `state` asks for the dismissed. */
  listIssues(params: Record<string, string | string[]>): Observable<IssueListResult> {
    return this.http.get<IssueListResult>('/api/issues', { params });
  }

  /** One page of the source files list. */
  listFiles(params: Record<string, string | string[]>): Observable<FileTableResult> {
    return this.http.get<FileTableResult>('/api/files/list', { params });
  }

  /** Repositories offered by the files list's Repository filter. */
  fileRepositories(params: Record<string, string | string[]>): Observable<ListOptionsResult> {
    return this.http.get<ListOptionsResult>('/api/files/list/repositories', { params });
  }

  /** Sources offered by the files list's Source filter. */
  fileSources(params: Record<string, string | string[]>): Observable<ListOptionsResult> {
    return this.http.get<ListOptionsResult>('/api/files/list/sources', { params });
  }

  /** One page of the people list, searched, filtered and sorted as the parameters say (see `persons/people-query.ts`). */
  listPersons(params: Record<string, string | string[]>): Observable<PersonListResult> {
    return this.http.get<PersonListResult>('/api/persons/list', { params });
  }

  /** The surnames a surname filter on the people list can pick from, under the list's other filters, narrowed by `find`. */
  personSurnames(params: Record<string, string | string[]>): Observable<SurnameOptionsResult> {
    return this.http.get<SurnameOptionsResult>('/api/persons/list/surnames', { params });
  }

  /** The persons added last. */
  recentPersons(limit: number): Observable<SearchResult> {
    return this.http.get<SearchResult>(`/api/persons`, { params: { limit } });
  }

  /**
   * The signed-in user's own preferences. `personId` is who the reader is as their browser keeps it, which the server
   * answers with for a shared password's session alone.
   */
  preferences(personId?: string): Observable<PreferencesView> {
    return this.http.get<PreferencesView>('/api/preferences', { params: personId ? { personId } : {} });
  }

  /** How the signed-in user has arranged the home page. */
  homeLayout(): Observable<StoredLayout> {
    return this.http.get<StoredLayout>('/api/preferences/home');
  }

  /** The records the signed-in user last opened, newest first. */
  recentRecords(): Observable<{ records: OpenedRecordView[] }> {
    return this.http.get<{ records: OpenedRecordView[] }>('/api/preferences/recent');
  }

  /** The records the signed-in user has pinned, newest first. */
  pinnedRecords(): Observable<{ records: NamedRecordView[] }> {
    return this.http.get<{ records: NamedRecordView[] }>('/api/preferences/pins');
  }

  /** What these records are called, at most 50 of them, in the order given, without those the reader cannot read. */
  namedRecords(records: RecordRef[]): Observable<{ records: AskedRecordView[] }> {
    return this.http.get<{ records: AskedRecordView[] }>('/api/home/records', { params: { record: records.map(({ type, id }) => `${type}:${id}`) } });
  }

  /** The newest saves of the tree's records, newest first, for whoever reads everything. */
  latestChanges(limit: number): Observable<{ changes: ChangeView[] }> {
    return this.http.get<{ changes: ChangeView[] }>('/api/changes', { params: { limit } });
  }

  /** The family the home page shows the reader, with `personId` as for `preferences`. */
  homeFamily(personId?: string): Observable<HomeFamilyView> {
    return this.http.get<HomeFamilyView>('/api/home/family', { params: personId ? { personId } : {} });
  }

  /** The tree's events on the day and month of `date`, the reader's own as YYYY-MM-DD, in earlier years. */
  homeDay(date: string): Observable<HomeDayView> {
    return this.http.get<HomeDayView>('/api/home/on-this-day', { params: { date } });
  }

  /** The person to meet on `date`, given as for `homeDay`, with `personId` as for `preferences`; null when there is nobody. */
  homeSomeone(date: string, personId?: string): Observable<{ personId: string | null }> {
    return this.http.get<{ personId: string | null }>('/api/home/someone', { params: personId ? { date, personId } : { date } });
  }

  /** Whether public access is on and what it gives the public, which anyone may ask. */
  access(): Observable<AccessView> {
    return this.http.get<AccessView>('/api/access');
  }

  /** Public access and how living people show to each audience, for an admin. */
  adminAccess(): Observable<AdminAccessView> {
    return this.http.get<AdminAccessView>('/api/admin/access');
  }

  /** The shared passwords, passwords included, for an admin. */
  sharedPasswords(): Observable<SharedPasswordView[]> {
    return this.http.get<SharedPasswordView[]>('/api/admin/shared-passwords');
  }

  /** The site's name and how maps are drawn, which anyone may ask. */
  site(): Observable<SiteView> {
    return this.http.get<SiteView>('/api/site');
  }

  /** The system settings, for an admin. */
  adminSystem(): Observable<AdminSystemView> {
    return this.http.get<AdminSystemView>('/api/admin/system');
  }

  /** What is set for everyone's home page, for an admin. */
  adminHome(): Observable<AdminHomeView> {
    return this.http.get<AdminHomeView>('/api/admin/home');
  }

  /** A page of the users and their roles, for an admin, searched, filtered by role, sorted and paged as `params` say. */
  listUsers(params: Record<string, string | string[]>): Observable<UserTableResult> {
    return this.http.get<UserTableResult>('/api/admin/users', { params });
  }
}
