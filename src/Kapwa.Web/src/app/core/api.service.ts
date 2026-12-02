import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { CitationView, PedigreeView, PersonView, SearchResult } from './models';

export interface TreeSummary {
  id: string;
  name: string;
  version: number;
}

/** The address an image is loaded from; the browser fetches it itself, with the session cookie. */
export function mediaUrl(treeId: string, mediaId: string): string {
  return `/api/trees/${treeId}/media/${mediaId}`;
}

@Injectable({ providedIn: 'root' })
export class ApiService {
  private readonly http = inject(HttpClient);

  trees(): Observable<TreeSummary[]> {
    return this.http.get<TreeSummary[]>('/api/trees');
  }

  person(treeId: string, personId: string): Observable<PersonView> {
    return this.http.get<PersonView>(`/api/trees/${treeId}/persons/${personId}`);
  }

  pedigree(treeId: string, personId: string): Observable<PedigreeView> {
    return this.http.get<PedigreeView>(`/api/trees/${treeId}/persons/${personId}/pedigree`);
  }

  citation(treeId: string, citationId: string): Observable<CitationView> {
    return this.http.get<CitationView>(`/api/trees/${treeId}/citations/${citationId}`);
  }

  search(treeId: string, q: string): Observable<SearchResult> {
    return this.http.get<SearchResult>(`/api/trees/${treeId}/search`, { params: { q } });
  }
}
