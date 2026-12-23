import { IssueView } from '../core/models';

/** An issue as the list gives it, about a person with no people beside it, unless more is given. */
export function issueView(key: string, overrides: Partial<IssueView> = {}): IssueView {
  return {
    key,
    fingerprint: `${key}-values`,
    kind: 'fact_before_birth',
    category: 'data',
    detail: null,
    record: { type: 'person', id: 'p1' },
    personIds: [],
    factType: null,
    date: null,
    otherDate: null,
    canMakePrivate: false,
    untrusted: { record: null, locator: null, people: [] },
    ...overrides,
  };
}
