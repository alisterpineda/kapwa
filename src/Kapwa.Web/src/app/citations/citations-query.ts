import { ListQuerySpec } from '../core/list-query';

export type CitationSortKey = 'source' | 'locator' | 'date' | 'names' | 'unlinked' | 'images' | 'added';
export type CitationFilterKind = 'source' | 'repository' | 'date' | 'unlinked' | 'images';

export const citationSortKeys: readonly CitationSortKey[] = ['source', 'locator', 'date', 'names', 'unlinked', 'images', 'added'];

export const citationQuerySpec: ListQuerySpec<CitationSortKey, CitationFilterKind> = {
  sorts: citationSortKeys,
  defaultSort: 'added',
  defaultDir: 'desc',
  filters: {
    source: 'pick',
    repository: 'pick',
    date: 'year',
    unlinked: 'presence',
    images: 'presence',
  },
};
