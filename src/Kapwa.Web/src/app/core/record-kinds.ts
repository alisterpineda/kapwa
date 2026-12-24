/**
 * Each kind of record that has a list page: the page's path, the name it goes by in the sidebar and the command palette,
 * and the icon both draw it with.
 */
export const recordKinds = {
  persons: { path: '/persons', label: 'People', icon: 'lucideUsers' },
  citations: { path: '/citations', label: 'Citations', icon: 'lucideFileText' },
  researchNotes: { path: '/research', label: 'Research notes', icon: 'lucideNotebookPen' },
  places: { path: '/places', label: 'Places', icon: 'lucideMapPin' },
  sources: { path: '/sources', label: 'Sources', icon: 'lucideBook' },
  repositories: { path: '/repositories', label: 'Repositories', icon: 'lucideLandmark' },
  files: { path: '/files', label: 'Files', icon: 'lucideFolder' },
} as const;

export type RecordKind = keyof typeof recordKinds;

/** The list of issues, which is no kind of record; the sidebar and the command palette offer it to whoever may edit. */
export const issuesPage = { path: '/issues', label: 'Issues', icon: 'lucideTriangleAlert' } as const;
