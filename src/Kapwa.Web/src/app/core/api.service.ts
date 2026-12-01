import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';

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
}
