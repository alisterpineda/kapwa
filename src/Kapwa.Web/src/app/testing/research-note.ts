import { HttpTestingController } from '@angular/common/http/testing';
import { RouterTestingHarness } from '@angular/router/testing';
import { vi } from 'vitest';
import { ResearchNoteTableItem, ResearchNoteView } from '../core/models';
import { openRequest, pendingRequest } from './http';

/** A research note with a title alone, unless more is given. */
export function researchNote(overrides: Partial<ResearchNoteView> = {}): ResearchNoteView {
  return {
    id: 'n1',
    version: 1,
    state: null,
    date: null,
    addedAt: '2026-12-01T00:00:00Z',
    nextCitationNumber: 1,
    people: [],
    facts: [],
    relationships: [],
    citations: [],
    sources: [],
    repositories: [],
    notes: [],
    isPrivate: false,
    untrusted: { title: 'When was Ana born?', text: null },
    ...overrides,
  };
}

/** A research note as the list gives it, with a title alone, unless more is given. */
export function researchNoteItem(id: string, overrides: Partial<ResearchNoteTableItem> = {}): ResearchNoteTableItem {
  return {
    id,
    state: null,
    date: null,
    addedAt: '2026-12-01T10:00:00Z',
    factIds: [],
    relationshipIds: [],
    isPrivate: false,
    untrusted: { title: `Note ${id}` },
    ...overrides,
  };
}

/** Answers a record page's read of the research notes linked to its record, with none unless some are given. */
export async function answerLinkedResearch(http: HttpTestingController, notes: ResearchNoteTableItem[] = []): Promise<void> {
  const request = await openRequest(http, (r) => r.url === '/api/research-notes/list');
  request.flush({ results: notes, total: notes.length, page: 1, pageSize: 200 });
}

/** Opens the page of note `n1`, signed in with the role, and answers its request with the note, or with a 404 for null. */
export async function openResearchNote(http: HttpTestingController, note: ResearchNoteView | null, role = 'editor'): Promise<HTMLElement> {
  const created = RouterTestingHarness.create('/research/n1');
  await vi.waitFor(() => http.expectOne('/api/auth/me').flush({ userId: 'u1', userName: 'owner', role }));
  const harness = await created;
  const request = await pendingRequest(http, '/api/research-notes/n1');
  if (note) {
    request.flush(note);
  } else {
    request.flush({ code: 'research_note_not_found', message: 'no' }, { status: 404, statusText: 'Not Found' });
  }
  await harness.fixture.whenStable();
  harness.detectChanges();
  return harness.routeNativeElement as HTMLElement;
}
