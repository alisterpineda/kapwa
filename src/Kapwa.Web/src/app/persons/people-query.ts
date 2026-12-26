import { ListQuerySpec } from '../core/list-query';

export type SortKey = 'name' | 'sex' | 'status' | 'born' | 'died' | 'citations' | 'unsourced' | 'parents' | 'added';
export type FilterKind = 'surname' | 'born' | 'died' | 'unsourced' | 'parents' | 'citations';

export const sortKeys: readonly SortKey[] = ['name', 'sex', 'status', 'born', 'died', 'citations', 'unsourced', 'parents', 'added'];
export const sexValues = ['male', 'female', 'other', 'unknown'] as const;
export const statusValues = ['living', 'deceased', 'unknown'] as const;

export const fullSpec: ListQuerySpec<SortKey, FilterKind> = {
  sorts: sortKeys,
  defaultSort: 'added',
  defaultDir: 'desc',
  facets: { sex: sexValues, status: statusValues },
  filters: {
    surname: 'pick',
    born: 'year',
    died: 'year',
    unsourced: 'presence',
    parents: 'presence',
    citations: 'presence',
  },
};

/** For a reader who is given no life status. */
export const readerSpec: ListQuerySpec<SortKey, FilterKind> = {
  ...fullSpec,
  sorts: sortKeys.filter((s) => s !== 'status'),
  facets: { sex: sexValues },
};
