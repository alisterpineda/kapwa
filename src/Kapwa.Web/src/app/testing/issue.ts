import { IssueView } from '../core/models';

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
