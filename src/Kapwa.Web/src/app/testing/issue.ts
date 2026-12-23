import { HttpTestingController, TestRequest } from '@angular/common/http/testing';
import { IssueView } from '../core/models';
import { expect } from 'vitest';
import { openRequest } from './http';

/** An issue as the list gives it, about a person with no people beside it, unless more is given. */
export function issueView(key: string, overrides: Partial<IssueView> = {}): IssueView {
  const record: IssueView['record'] = overrides.record ?? { type: 'person', id: 'p1' };
  return {
    key,
    fingerprint: `${key}-values`,
    kind: 'fact_before_birth',
    category: 'data',
    detail: null,
    record,
    records: [record],
    personIds: [],
    factType: null,
    date: null,
    otherDate: null,
    canMakePrivate: false,
    untrusted: { record: null, locator: null, people: [], records: [{ title: null, locator: null }] },
    ...overrides,
  };
}

/** An issue about `record`, called `title` and `locator`, that names the people beside it: their IDs are x1, x2 and so on. */
export function namingPeople(
  names: string[],
  record: IssueView['record'] = { type: 'person', id: 'p1' },
  title: string | null = null,
  locator: string | null = null,
): Pick<IssueView, 'record' | 'records' | 'personIds' | 'untrusted'> {
  const ids = names.map((_, i) => `x${i + 1}`);
  return {
    record,
    records: [record, ...ids.map((id) => ({ type: 'person' as const, id }))],
    personIds: ids,
    untrusted: {
      record: title,
      locator,
      people: names,
      records: [{ title, locator }, ...names.map((name) => ({ title: name || null, locator: null }))],
    },
  };
}

/** Answers a record page's read of the issues that show on it, with none unless some are given, and returns the request. */
export async function answerRecordIssues(http: HttpTestingController, issues: IssueView[] = []): Promise<TestRequest> {
  const request = await openRequest(http, (r) => r.url === '/api/issues');
  request.flush({ results: issues, total: issues.length, page: 1, pageSize: 200, checkedAt: '2026-12-23T00:00:00Z', mayBeOutOfDate: false });
  return request;
}

/** Expects that `request` asked for the issues of `record` and that `notice`, the page's notice, says `sentence` first. */
export function expectRecordIssues(request: TestRequest, record: IssueView['record'], notice: Element | null, sentence: string): void {
  expect(request.request.params.get('recordType')).toBe(record.type);
  expect(request.request.params.get('recordId')).toBe(record.id);
  expect(notice?.querySelector('li')?.textContent?.trim()).toBe(sentence);
}
