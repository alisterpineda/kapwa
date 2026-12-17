import { ParamMap, Params } from '@angular/router';

/**
 * What the People page shows, read from its address and written back to it. The address carries the same parameters
 * the people list API reads, so a link, a reload or Back shows the same list:
 *
 *   q             the name search
 *   sex, status   values by comma: male, female, other, unknown; living, deceased
 *   surname       a surname to keep, repeated for more; surname.not, one to leave out
 *   born, died    before:YEAR, after:YEAR, between:YEAR-YEAR (both inclusive) or unknown
 *   unsourced, parents, citations   has or none
 *   sort, dir     the column and direction, left out for the default: date added, newest first
 *   page          from 1, left out for the first
 */
export type SortKey = 'name' | 'sex' | 'status' | 'born' | 'died' | 'citations' | 'unsourced' | 'parents' | 'added';
export type SortDir = 'asc' | 'desc';
export type YearOp = 'between' | 'before' | 'after' | 'unknown';
export type PresenceKind = 'unsourced' | 'parents' | 'citations';

/** One criterion added with Add filter. A filter not filled in yet, such as a surname filter with none picked, is not in the address. */
export type PeopleFilter =
  | { kind: 'surname'; op: 'any' | 'none'; values: string[] }
  | { kind: 'born' | 'died'; op: YearOp; from: number | null; to: number | null }
  | { kind: PresenceKind; op: 'has' | 'none' };

export type FilterKind = PeopleFilter['kind'];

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
export const statusValues = ['living', 'deceased'] as const;

/** The order a column sorts in first: oldest first for date added, which lists newest first by default, and ascending for the rest. */
export function defaultDir(sort: SortKey): SortDir {
  return sort === 'added' ? 'desc' : 'asc';
}

/** The address key a filter is kept under, which also tells two surname filters apart. */
export function filterKey(filter: PeopleFilter): string {
  return filter.kind === 'surname' && filter.op === 'none' ? 'surname.not' : filter.kind;
}

/** Whether a filter says enough to narrow the list: a surname picked, the years its kind needs. */
export function isFilled(filter: PeopleFilter): boolean {
  switch (filter.kind) {
    case 'surname':
      return filter.values.length > 0;
    case 'born':
    case 'died':
      return filter.op === 'unknown'
        ? true
        : filter.op === 'before'
          ? filter.to !== null
          : filter.op === 'after'
            ? filter.from !== null
            : filter.from !== null && filter.to !== null && filter.from <= filter.to;
    default:
      return true;
  }
}

/**
 * Reads the address. A value it cannot read is left out, as if it were not there, and so is life status, as a filter
 * or an order, for a reader who does not see it.
 */
export function parsePeopleQuery(params: ParamMap, readsStatus = true): PeopleQuery {
  const terms = (key: string, allowed: readonly string[]) =>
    [...new Set((params.get(key) ?? '').split(',').map((t) => t.trim()))].filter((t) => allowed.includes(t));
  const filters: PeopleFilter[] = [];
  // In the address's own order, so filters show in the order they were added.
  for (const key of params.keys) {
    const value = params.get(key) ?? '';
    if (key === 'surname' || key === 'surname.not') {
      const values = [...new Set(params.getAll(key).map((v) => v.trim()).filter((v) => v !== ''))];
      if (values.length > 0) {
        filters.push({ kind: 'surname', op: key === 'surname' ? 'any' : 'none', values });
      }
    } else if (key === 'born' || key === 'died') {
      const year = parseYearFilter(value);
      if (year) {
        filters.push({ kind: key, ...year });
      }
    } else if ((key === 'unsourced' || key === 'parents' || key === 'citations') && (value === 'has' || value === 'none')) {
      filters.push({ kind: key, op: value });
    }
  }

  const sortParam = params.get('sort');
  const sort: SortKey = sortKeys.includes(sortParam as SortKey) && (readsStatus || sortParam !== 'status') ? (sortParam as SortKey) : 'added';
  const dirParam = params.get('dir');
  const page = Number(params.get('page'));
  return {
    q: (params.get('q') ?? '').trim(),
    sex: terms('sex', sexValues),
    status: readsStatus ? terms('status', statusValues) : [],
    filters,
    sort,
    dir: dirParam === 'asc' || dirParam === 'desc' ? dirParam : defaultDir(sort),
    page: Number.isInteger(page) && page > 1 ? page : 1,
  };
}

/** Writes the address: every part of the query that differs from the default, and every filter that is filled in. */
export function peopleQueryParams(query: PeopleQuery): Params {
  const params: Params = {};
  if (query.q !== '') {
    params['q'] = query.q;
  }
  if (query.sex.length > 0) {
    params['sex'] = query.sex.join(',');
  }
  if (query.status.length > 0) {
    params['status'] = query.status.join(',');
  }
  for (const filter of query.filters.filter(isFilled)) {
    params[filterKey(filter)] = filter.kind === 'surname' ? filter.values : filterValue(filter);
  }
  if (query.sort !== 'added' || query.dir !== 'desc') {
    params['sort'] = query.sort;
    if (query.dir !== defaultDir(query.sort)) {
      params['dir'] = query.dir;
    }
  }
  if (query.page > 1) {
    params['page'] = String(query.page);
  }
  return params;
}

/** Whether the query searches or filters at all, so the list could be shorter than the tree. */
export function isNarrowed(query: PeopleQuery): boolean {
  return query.q !== '' || query.sex.length > 0 || query.status.length > 0 || query.filters.some(isFilled);
}

function filterValue(filter: Exclude<PeopleFilter, { kind: 'surname' }>): string {
  if (filter.kind !== 'born' && filter.kind !== 'died') {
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

/** A year a born or died filter takes, from 1 to 9999, written as digits alone; null for anything else. */
export function parseFilterYear(text: string | undefined): number | null {
  const digits = text?.trim() ?? '';
  return /^\d{1,4}$/.test(digits) && Number(digits) >= 1 ? Number(digits) : null;
}

function parseYearFilter(value: string): { op: YearOp; from: number | null; to: number | null } | null {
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
