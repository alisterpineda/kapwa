import { HttpTestingController } from '@angular/common/http/testing';
import { RouterTestingHarness } from '@angular/router/testing';
import { vi } from 'vitest';
import { MemoTableItem, MemoView } from '../core/models';
import { openRequest, pendingRequest } from './http';

/** A memo with a title alone, unless more is given. */
export function memo(overrides: Partial<MemoView> = {}): MemoView {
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
    memos: [],
    isPrivate: false,
    untrusted: { title: 'When was Ana born?', text: null },
    ...overrides,
  };
}

/** A memo as the list gives it, with a title alone, unless more is given. */
export function memoItem(id: string, overrides: Partial<MemoTableItem> = {}): MemoTableItem {
  return {
    id,
    state: null,
    date: null,
    addedAt: '2026-12-01T10:00:00Z',
    people: [],
    factIds: [],
    relationshipIds: [],
    isPrivate: false,
    untrusted: { title: `Memo ${id}` },
    ...overrides,
  };
}

/** Answers a record page's read of the memos linked to its record, with none unless some are given. */
export async function answerLinkedMemos(http: HttpTestingController, memos: MemoTableItem[] = []): Promise<void> {
  const request = await openRequest(http, (r) => r.url === '/api/memos/list');
  request.flush({ results: memos, total: memos.length, page: 1, pageSize: 200 });
}

/** Opens the page of memo `n1`, signed in with the role, and answers its request with the memo, or with a 404 for null. */
export async function openMemo(http: HttpTestingController, memo: MemoView | null, role = 'editor'): Promise<HTMLElement> {
  const created = RouterTestingHarness.create('/memos/n1');
  await vi.waitFor(() => http.expectOne('/api/auth/me').flush({ userId: 'u1', userName: 'owner', role }));
  const harness = await created;
  const request = await pendingRequest(http, '/api/memos/n1');
  if (memo) {
    request.flush(memo);
  } else {
    request.flush({ code: 'memo_not_found', message: 'no' }, { status: 404, statusText: 'Not Found' });
  }
  await harness.fixture.whenStable();
  harness.detectChanges();
  return harness.routeNativeElement as HTMLElement;
}
