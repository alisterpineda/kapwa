import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { CitationView, PersonView } from './models';

export interface TreeSummary {
  id: string;
  name: string;
  version: number;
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

  citation(treeId: string, citationId: string): Observable<CitationView> {
    return this.http.get<CitationView>(`/api/trees/${treeId}/citations/${citationId}`);
  }
}
