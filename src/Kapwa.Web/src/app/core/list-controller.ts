import { DestroyRef, Signal, computed, effect, inject, signal, untracked } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Params, Router } from '@angular/router';
import { Observable, catchError, debounceTime, distinctUntilChanged, map, of, startWith, switchMap } from 'rxjs';
import { FilterPickOption } from './filter-chip';
import {
  ListColumnDef,
  ListFilter,
  ListQuerySpec,
  ListQueryState,
  isListFilterFilled,
  isListNarrowed,
  listFilterKey,
  listQueryParams,
  loadListColumns,
  newListFilter,
  parseListQuery,
  saveListColumns,
} from './list-query';

export interface ListControllerColumn<C extends string, S extends string> extends ListColumnDef<C, S> {
  /** Optional predicate hiding this column from readers who should not see it (e.g. Status for viewers, Files when off). */
  visible?: () => boolean;
}

export interface ListControllerConfig<S extends string, K extends string, C extends string> {
  spec: ListQuerySpec<S, K> | Signal<ListQuerySpec<S, K>>;
  /** Spec used when writing query params (defaults to `spec`). */
  writeSpec?: ListQuerySpec<S, K>;
  filterKinds: readonly K[];
  /** Optional predicate hiding a filter kind from the Add filter menu and chips. */
  filterVisible?: (kind: K) => boolean;
  columns: readonly ListControllerColumn<C, S>[];
  defaultColumns: readonly C[];
  columnsStorageKey: string;
  pageSize: number;
  /** Optional extra query params to preserve when navigating (e.g. `?file=` on Files). */
  extraParams?: () => Params;
  /** Optional loader for pick-list filter options, keyed by filter kind. */
  loadPickOptions?: (kind: K, params: Record<string, string | string[]>) => Observable<FilterPickOption[]>;
}

/**
 * Shared state and interaction controller for URL-backed list pages: debounced search (cleaned up on destroy),
 * removable filter chips, pick-filter option loading tagged by kind, sorting, paging, and persisted columns.
 */
export function createListController<S extends string, K extends string, C extends string>(config: ListControllerConfig<S, K, C>) {
  const route = inject(ActivatedRoute);
  const router = inject(Router);
  const destroyRef = inject(DestroyRef);

  const specSignal: Signal<ListQuerySpec<S, K>> = typeof config.spec === 'function' ? config.spec : computed(() => config.spec as ListQuerySpec<S, K>);
  const writeSpec = () => config.writeSpec ?? specSignal();
  const allColumnKeys: readonly C[] = config.columns.map((c) => c.key);

  const paramMap = toSignal(route.queryParamMap, { initialValue: route.snapshot.queryParamMap });
  const query = computed<ListQueryState<S, K>>(() => parseListQuery(paramMap(), specSignal()));

  const pending = signal<ListFilter<K>[]>([]);
  const openFilter = signal<string | null>(null);
  const pickFind = signal('');
  const knownLabels = signal<ReadonlyMap<string, string>>(new Map());
  const searchText = signal(query().q);
  let searchTimer: ReturnType<typeof setTimeout> | undefined;

  destroyRef.onDestroy(() => clearTimeout(searchTimer));

  effect(() => {
    const q = query().q;
    untracked(() => {
      if (searchText().trim() !== q) {
        searchText.set(q);
      }
    });
  });

  const isFilterAllowed = (kind: K) => (config.filterVisible ? config.filterVisible(kind) : true);

  const chips = computed(() => {
    const inAddress = query().filters.filter((f) => isFilterAllowed(f.kind));
    const keys = new Set(inAddress.map(listFilterKey));
    return [...inAddress, ...pending().filter((f) => isFilterAllowed(f.kind) && !keys.has(listFilterKey(f)))].map((filter) => ({
      key: listFilterKey(filter),
      filter,
    }));
  });

  const addable = computed(() => {
    const kinds = chips().map((c) => c.filter.kind);
    const filters = specSignal().filters;
    return config.filterKinds
      .filter(isFilterAllowed)
      .filter((k) => (filters[k] === 'pick' ? kinds.filter((x) => x === k).length < 2 : !kinds.includes(k)));
  });

  const narrowed = computed(() => isListNarrowed(query()) || pending().length > 0 || searchText().trim() !== '');

  const requestParams = computed<Record<string, string | string[]>>(() => ({
    ...(listQueryParams(query(), writeSpec()) as Record<string, string | string[]>),
    pageSize: String(config.pageSize),
  }));

  const openPickKind = computed<K | null>(() => {
    const key = openFilter();
    if (!key) {
      return null;
    }
    const kind = (key.endsWith('.not') ? key.slice(0, -4) : key) as K;
    return specSignal().filters[kind] === 'pick' ? kind : null;
  });

  type TaggedOptions = { kind: K; options: FilterPickOption[] } | null;

  const pickOptions: Signal<TaggedOptions> = config.loadPickOptions
    ? toSignal(
        toObservable(
          computed(() => {
            const kind = openPickKind();
            if (!kind) {
              return null;
            }
            const all = { ...(listQueryParams(query(), writeSpec()) as Record<string, string | string[]>) };
            delete all['page'];
            delete all['sort'];
            delete all['dir'];
            delete all[kind];
            delete all[`${kind}.not`];
            const find = pickFind().trim();
            return { kind, params: find === '' ? all : { ...all, find } };
          }),
        ).pipe(
          debounceTime(200),
          distinctUntilChanged((a, b) => JSON.stringify(a) === JSON.stringify(b)),
          switchMap((req) => {
            if (req === null) {
              return of<TaggedOptions>(null);
            }
            return config.loadPickOptions!(req.kind, req.params).pipe(
              map((options): TaggedOptions => ({ kind: req.kind, options })),
              catchError(() => of<TaggedOptions>({ kind: req.kind, options: [] })),
              startWith<TaggedOptions>(null),
            );
          }),
        ),
        { initialValue: null },
      )
    : computed<TaggedOptions>(() => null);

  function rememberLabels(entries: Iterable<[string, string]>): void {
    const next = new Map(knownLabels());
    let changed = false;
    for (const [id, label] of entries) {
      if (next.get(id) !== label) {
        next.set(id, label);
        changed = true;
      }
    }
    if (changed) {
      knownLabels.set(next);
    }
  }

  effect(() => {
    const loaded = pickOptions();
    if (!loaded || loaded.options.length === 0) {
      return;
    }
    untracked(() => rememberLabels(loaded.options.map((o) => [o.value, o.label] as [string, string])));
  });

  function optionsFor(key: string, kind: K): FilterPickOption[] | null {
    if (openFilter() !== key) {
      return null;
    }
    const loaded = pickOptions();
    return loaded?.kind === kind ? loaded.options : null;
  }

  const availableColumns = computed(() => config.columns.filter((c) => !c.visible || c.visible()));
  const shown = signal<C[]>(loadListColumns(config.columnsStorageKey, allColumnKeys, config.defaultColumns));
  const shownColumns = computed(() => availableColumns().filter((c) => shown().includes(c.key)));

  function navigate(next: ListQueryState<S, K>): void {
    const params: Params = { ...listQueryParams(next, writeSpec()), ...(config.extraParams ? config.extraParams() : {}) };
    void router.navigate([], { relativeTo: route, queryParams: params, replaceUrl: true });
  }

  function typed(text: string): void {
    searchText.set(text);
    clearTimeout(searchTimer);
    searchTimer = setTimeout(() => applySearch(), 300);
  }

  function applySearch(): void {
    clearTimeout(searchTimer);
    const q = searchText().trim();
    if (q !== query().q) {
      navigate({ ...query(), q, page: 1 });
    }
  }

  function clearSearch(): void {
    searchText.set('');
    applySearch();
  }

  function setFacet(facet: string, values: string[]): void {
    navigate({ ...query(), facets: { ...query().facets, [facet]: values }, page: 1 });
  }

  function addFilter(kind: K): void {
    const taken = chips().find((c) => c.filter.kind === kind);
    let filter = newListFilter(kind, specSignal().filters[kind]);
    if (filter.mode === 'pick' && taken?.filter.mode === 'pick') {
      filter = { ...filter, op: taken.filter.op === 'any' ? 'none' : 'any' };
    }
    if (isListFilterFilled(filter)) {
      navigate({ ...query(), filters: [...query().filters, filter], page: 1 });
    } else {
      pending.update((list) => [...list, filter]);
    }
    setTimeout(() => openFilter.set(listFilterKey(filter)));
  }

  function changeFilter(key: string, changed: ListFilter<K>): void {
    const newKey = listFilterKey(changed);
    let next = changed;
    const clash = newKey !== key ? chips().find((c) => c.key === newKey) : undefined;
    if (clash?.filter.mode === 'pick' && next.mode === 'pick') {
      next = { ...next, values: [...new Set([...clash.filter.values, ...next.values])] };
    }
    const kept = query().filters.filter((f) => listFilterKey(f) !== newKey || newKey === key);
    const index = kept.findIndex((f) => listFilterKey(f) === key);
    const filters = isListFilterFilled(next)
      ? index >= 0
        ? kept.map((f, i) => (i === index ? next : f))
        : [...kept, next]
      : kept.filter((_, i) => i !== index);
    pending.update((list) => [
      ...list.filter((f) => listFilterKey(f) !== key && listFilterKey(f) !== newKey),
      ...(isListFilterFilled(next) ? [] : [next]),
    ]);
    if (openFilter() === key) {
      openFilter.set(newKey);
    }
    navigate({ ...query(), filters, page: 1 });
  }

  function removeFilter(key: string): void {
    pending.update((list) => list.filter((f) => listFilterKey(f) !== key));
    if (openFilter() === key) {
      openFilter.set(null);
    }
    if (query().filters.some((f) => listFilterKey(f) === key)) {
      navigate({ ...query(), filters: query().filters.filter((f) => listFilterKey(f) !== key), page: 1 });
    }
  }

  function reset(): void {
    clearTimeout(searchTimer);
    pending.set([]);
    openFilter.set(null);
    searchText.set('');
    const emptyFacets: Record<string, string[]> = {};
    for (const key of Object.keys(specSignal().facets ?? {})) {
      emptyFacets[key] = [];
    }
    navigate({ ...query(), q: '', facets: emptyFacets, filters: [], page: 1 });
  }

  function sortBy(sort: S): void {
    const q = query();
    const dir = q.sort === sort && q.dir === 'asc' ? 'desc' : 'asc';
    navigate({ ...q, sort, dir, page: 1 });
  }

  function ariaSort(sort: S): string {
    const q = query();
    return q.sort !== sort ? 'none' : q.dir === 'asc' ? 'ascending' : 'descending';
  }

  function goToPage(page: number): void {
    navigate({ ...query(), page });
  }

  function saveColumns(keys: C[]): void {
    shown.set(keys);
    saveListColumns(config.columnsStorageKey, keys);
  }

  function toggleColumn(key: C): void {
    const hiding = shown().includes(key);
    saveColumns(hiding ? shown().filter((k) => k !== key) : allColumnKeys.filter((k) => k === key || shown().includes(k)));
    if (hiding && query().sort === config.columns.find((c) => c.key === key)?.sort) {
      navigate({ ...query(), sort: specSignal().defaultSort, dir: specSignal().defaultDir ?? 'desc', page: 1 });
    }
  }

  function resetColumns(): void {
    const sortColumn = config.columns.find((c) => c.sort === query().sort);
    saveColumns([...config.defaultColumns]);
    if (sortColumn && !config.defaultColumns.includes(sortColumn.key)) {
      navigate({ ...query(), sort: specSignal().defaultSort, dir: specSignal().defaultDir ?? 'desc', page: 1 });
    }
  }

  return {
    query,
    searchText,
    openFilter,
    pickFind,
    knownLabels,
    chips,
    addable,
    narrowed,
    requestParams,
    availableColumns,
    shown,
    shownColumns,
    optionsFor,
    rememberLabels,
    navigate,
    typed,
    applySearch,
    clearSearch,
    setFacet,
    addFilter,
    changeFilter,
    removeFilter,
    reset,
    sortBy,
    ariaSort,
    goToPage,
    toggleColumn,
    resetColumns,
  };
}
