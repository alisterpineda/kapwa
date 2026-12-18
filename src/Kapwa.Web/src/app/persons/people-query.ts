import { ParamMap, Params } from '@angular/router';
import {
  ListFilter,
  ListQuerySpec,
  ListQueryState,
  SortDir,
  defaultSortDir,
  isListFilterFilled,
  isListNarrowed,
  listFilterKey,
  listQueryParams,
  parseListQuery,
} from '../core/list-query';

export type SortKey = 'name' | 'sex' | 'status' | 'born' | 'died' | 'citations' | 'unsourced' | 'parents' | 'added';
export type FilterKind = 'surname' | 'born' | 'died' | 'unsourced' | 'parents' | 'citations';
export type PeopleFilter = ListFilter<FilterKind>;

export interface PeopleQuery {
  q: string;
  sex: string[];
  status: string[];
  filters: PeopleFilter[];
  sort: SortKey;
  dir: SortDir;
  page: number;
}

export const sortKeys: readonly SortKey[] = ['name', 'sex', 'status', 'born', 'died', 'citations', 'unsourced', 'parents', 'added'];
export const sexValues = ['male', 'female', 'other', 'unknown'] as const;
export const statusValues = ['living', 'deceased', 'unknown'] as const;

const fullSpec: ListQuerySpec<SortKey, FilterKind> = {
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

const readerSpec: ListQuerySpec<SortKey, FilterKind> = {
  ...fullSpec,
  sorts: sortKeys.filter((s) => s !== 'status'),
  facets: { sex: sexValues },
};

export function defaultDir(sort: SortKey): SortDir {
  return defaultSortDir(sort, 'added', 'desc');
}

export const filterKey = listFilterKey;
export const isFilled = isListFilterFilled;

export function parsePeopleQuery(params: ParamMap, readsStatus = true): PeopleQuery {
  const state = parseListQuery(params, readsStatus ? fullSpec : readerSpec);
  return {
    q: state.q,
    sex: state.facets['sex'] ?? [],
    status: state.facets['status'] ?? [],
    filters: state.filters,
    sort: state.sort,
    dir: state.dir,
    page: state.page,
  };
}

export function peopleQueryParams(query: PeopleQuery): Params {
  const state: ListQueryState<SortKey, FilterKind> = {
    q: query.q,
    facets: { sex: query.sex, status: query.status },
    filters: query.filters,
    sort: query.sort,
    dir: query.dir,
    page: query.page,
  };
  return listQueryParams(state, fullSpec);
}

export function isNarrowed(query: PeopleQuery): boolean {
  return isListNarrowed({
    q: query.q,
    facets: { sex: query.sex, status: query.status },
    filters: query.filters,
    sort: query.sort,
    dir: query.dir,
    page: query.page,
  });
}
