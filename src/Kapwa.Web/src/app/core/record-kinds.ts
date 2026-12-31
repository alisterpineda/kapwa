import type { PageRecordType } from './models';

/**
 * Each kind of record that has a list page: the page's path, the name it goes by in the sidebar and the command palette,
 * and the icon both draw it with.
 */
export const recordKinds = {
  persons: { path: '/persons', label: 'People', icon: 'lucideUsers' },
  citations: { path: '/citations', label: 'Citations', icon: 'lucideFileText' },
  memos: { path: '/memos', label: 'Memos', icon: 'lucideNotebookPen' },
  places: { path: '/places', label: 'Places', icon: 'lucideMapPin' },
  sources: { path: '/sources', label: 'Sources', icon: 'lucideBook' },
  repositories: { path: '/repositories', label: 'Repositories', icon: 'lucideLandmark' },
  files: { path: '/files', label: 'Files', icon: 'lucideFolder' },
} as const;

export type RecordKind = keyof typeof recordKinds;

/** The list of issues, which is no kind of record; the sidebar and the command palette offer it to whoever reads everything. */
export const issuesPage = { path: '/issues', label: 'Issues', icon: 'lucideTriangleAlert' } as const;

/** The list page each kind of record with a page of its own sits under. */
export const recordPages = {
  person: recordKinds.persons,
  place: recordKinds.places,
  source: recordKinds.sources,
  citation: recordKinds.citations,
  repository: recordKinds.repositories,
  memo: recordKinds.memos,
} as const satisfies Record<PageRecordType, unknown>;

/** What one record of each kind with a page of its own is called. */
export const recordNouns: Record<PageRecordType, string> = {
  person: 'Person',
  place: 'Place',
  source: 'Source',
  citation: 'Citation',
  repository: 'Repository',
  memo: 'Memo',
};
