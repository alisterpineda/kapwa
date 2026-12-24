import { ParamMap, Params } from '@angular/router';
import { readPreference, writePreference } from './preferences';

export type SortDir = 'asc' | 'desc';
export type YearOp = 'between' | 'before' | 'after' | 'unknown';

export interface PickListFilter<K extends string = string> {
  kind: K;
  mode: 'pick';
  op: 'any' | 'none';
  values: string[];
}

export interface YearListFilter<K extends string = string> {
  kind: K;
  mode: 'year';
  op: YearOp;
  from: number | null;
  to: number | null;
}

export interface PresenceListFilter<K extends string = string> {
  kind: K;
  mode: 'presence';
  op: 'has' | 'none';
}

export type ListFilter<K extends string = string> = PickListFilter<K> | YearListFilter<K> | PresenceListFilter<K>;

export type FilterMode = ListFilter['mode'];

export interface ListQuerySpec<S extends string, K extends string> {
  sorts: readonly S[];
  defaultSort: S;
  defaultDir?: SortDir;
  /** Pinned multi-value facet filters, each mapping a URL key to its allowed values. */
  facets?: Record<string, readonly string[]>;
  /** Removable chip filters, each mapping a filter kind to its mode. */
  filters: Record<K, FilterMode>;
}

export interface ListQueryState<S extends string, K extends string> {
  q: string;
  facets: Record<string, string[]>;
  filters: ListFilter<K>[];
  sort: S;
  dir: SortDir;
  page: number;
}

export function defaultSortDir<S extends string>(sort: S, defaultSort: S, defaultDir: SortDir = 'desc'): SortDir {
  return sort === defaultSort ? defaultDir : 'asc';
}

export function listFilterKey(filter: ListFilter): string {
  return filter.mode === 'pick' && filter.op === 'none' ? `${filter.kind}.not` : filter.kind;
}

export function isListFilterFilled(filter: ListFilter): boolean {
  switch (filter.mode) {
    case 'pick':
      return filter.values.length > 0;
    case 'year':
      return filter.op === 'unknown'
        ? true
        : filter.op === 'before'
          ? filter.to !== null
          : filter.op === 'after'
            ? filter.from !== null
            : filter.from !== null && filter.to !== null && filter.from <= filter.to;
    case 'presence':
      return true;
  }
}

export function newListFilter<K extends string>(kind: K, mode: FilterMode): ListFilter<K> {
  switch (mode) {
    case 'pick':
      return { kind, mode: 'pick', op: 'any', values: [] };
    case 'year':
      return { kind, mode: 'year', op: 'before', from: null, to: null };
    case 'presence':
      return { kind, mode: 'presence', op: 'has' };
  }
}

/** The page number in an address: 1 when it has none, or one that is not a whole number above 1. */
export function parsePage(params: ParamMap): number {
  const page = Number(params.get('page'));
  return Number.isInteger(page) && page > 1 ? page : 1;
}

export function parseListQuery<S extends string, K extends string>(params: ParamMap, spec: ListQuerySpec<S, K>): ListQueryState<S, K> {
  const facets: Record<string, string[]> = {};
  for (const [key, allowed] of Object.entries(spec.facets ?? {})) {
    facets[key] = [...new Set((params.get(key) ?? '').split(',').map((t) => t.trim()))].filter((t) => allowed.includes(t));
  }

  const filters: ListFilter<K>[] = [];
  for (const key of params.keys) {
    const value = params.get(key) ?? '';
    const isNot = key.endsWith('.not');
    const kind = (isNot ? key.slice(0, -4) : key) as K;
    const mode = spec.filters[kind];
    if (!mode) {
      continue;
    }
    if (mode === 'pick') {
      const values = [...new Set(params.getAll(key).map((v) => v.trim()).filter((v) => v !== ''))];
      if (values.length > 0) {
        filters.push({ kind, mode: 'pick', op: isNot ? 'none' : 'any', values });
      }
    } else if (!isNot && mode === 'year') {
      const year = parseYearFilter(value);
      if (year) {
        filters.push({ kind, mode: 'year', ...year });
      }
    } else if (!isNot && mode === 'presence' && (value === 'has' || value === 'none')) {
      filters.push({ kind, mode: 'presence', op: value });
    }
  }

  const defaultDir = spec.defaultDir ?? 'desc';
  const sortParam = params.get('sort');
  const sort: S = spec.sorts.includes(sortParam as S) ? (sortParam as S) : spec.defaultSort;
  const dirParam = params.get('dir');
  return {
    q: (params.get('q') ?? '').trim(),
    facets,
    filters,
    sort,
    dir: dirParam === 'asc' || dirParam === 'desc' ? dirParam : defaultSortDir(sort, spec.defaultSort, defaultDir),
    page: parsePage(params),
  };
}

export function listQueryParams<S extends string, K extends string>(query: ListQueryState<S, K>, spec: ListQuerySpec<S, K>): Params {
  const params: Params = {};
  if (query.q !== '') {
    params['q'] = query.q;
  }
  for (const key of Object.keys(spec.facets ?? {})) {
    const values = query.facets[key] ?? [];
    if (values.length > 0) {
      params[key] = values.join(',');
    }
  }
  for (const filter of query.filters.filter(isListFilterFilled)) {
    params[listFilterKey(filter)] = filter.mode === 'pick' ? filter.values : formatNonPickFilter(filter);
  }
  const defaultDir = spec.defaultDir ?? 'desc';
  if (query.sort !== spec.defaultSort || query.dir !== defaultDir) {
    params['sort'] = query.sort;
    if (query.dir !== defaultSortDir(query.sort, spec.defaultSort, defaultDir)) {
      params['dir'] = query.dir;
    }
  }
  if (query.page > 1) {
    params['page'] = String(query.page);
  }
  return params;
}

export function isListNarrowed<S extends string, K extends string>(query: ListQueryState<S, K>): boolean {
  return (
    query.q !== '' ||
    Object.values(query.facets).some((values) => values.length > 0) ||
    query.filters.some(isListFilterFilled)
  );
}

/** A year a year filter takes, from 1 to 9999, written as digits alone; null for anything else. */
export function parseFilterYear(text: string | undefined): number | null {
  const digits = text?.trim() ?? '';
  return /^\d{1,4}$/.test(digits) && Number(digits) >= 1 ? Number(digits) : null;
}

export function parseYearFilter(value: string): { op: YearOp; from: number | null; to: number | null } | null {
  if (value === 'unknown') {
    return { op: 'unknown', from: null, to: null };
  }
  const [op, rest] = value.split(':', 2);
  if (op === 'before' && parseFilterYear(rest) !== null) {
    return { op, from: null, to: parseFilterYear(rest) };
  }
  if (op === 'after' && parseFilterYear(rest) !== null) {
    return { op, from: parseFilterYear(rest), to: null };
  }
  const [from, to] = (rest ?? '').split('-');
  if (op === 'between' && parseFilterYear(from) !== null && parseFilterYear(to) !== null && parseFilterYear(from)! <= parseFilterYear(to)!) {
    return { op, from: parseFilterYear(from), to: parseFilterYear(to) };
  }
  return null;
}

function formatNonPickFilter(filter: YearListFilter | PresenceListFilter): string {
  if (filter.mode === 'presence') {
    return filter.op;
  }
  switch (filter.op) {
    case 'before':
      return `before:${filter.to}`;
    case 'after':
      return `after:${filter.from}`;
    case 'between':
      return `between:${filter.from}-${filter.to}`;
    default:
      return 'unknown';
  }
}

export interface ListColumnDef<K extends string = string, S extends string = string> {
  key: K;
  label: string;
  /** What a click on the column's header sorts by; null for a column that does not sort. */
  sort: S | null;
  numeric?: boolean;
}

export function loadListColumns<K extends string>(storageKey: string, allKeys: readonly K[], defaults: readonly K[]): K[] {
  try {
    const saved: unknown = JSON.parse(readPreference(storageKey) ?? 'null');
    if (Array.isArray(saved)) {
      return allKeys.filter((k) => saved.includes(k));
    }
  } catch {
    // A value this page did not write is ignored.
  }
  return [...defaults];
}

export function saveListColumns<K extends string>(storageKey: string, keys: readonly K[]): void {
  writePreference(storageKey, JSON.stringify(keys));
}
