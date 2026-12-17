import { convertToParamMap } from '@angular/router';
import { isListNarrowed, listQueryParams, parseListQuery } from '../core/list-query';
import { citationQuerySpec } from './citations-query';

const parse = (params: Record<string, string | string[]>) => parseListQuery(convertToParamMap(params), citationQuerySpec);

describe('citations query', () => {
  it('reads every part of the address and writes it back the same', () => {
    const params = {
      q: 'baptism',
      source: ['s1', 's2'],
      'repository.not': ['r1'],
      date: 'between:1880-1910',
      unlinked: 'has',
      images: 'none',
      sort: 'date',
      dir: 'desc',
      page: '2',
    };
    const query = parse(params);
    expect(query.filters).toEqual([
      { kind: 'source', mode: 'pick', op: 'any', values: ['s1', 's2'] },
      { kind: 'repository', mode: 'pick', op: 'none', values: ['r1'] },
      { kind: 'date', mode: 'year', op: 'between', from: 1880, to: 1910 },
      { kind: 'unlinked', mode: 'presence', op: 'has' },
      { kind: 'images', mode: 'presence', op: 'none' },
    ]);
    expect(listQueryParams(query, citationQuerySpec)).toEqual(params);
    expect(isListNarrowed(query)).toBe(true);
  });

  it('leaves out invalid values and defaults', () => {
    const query = parse({ date: 'between:1920-1900', unlinked: 'maybe', sort: 'shoe', dir: 'up', page: '0' });
    expect(query).toEqual({ q: '', facets: {}, filters: [], sort: 'added', dir: 'desc', page: 1 });
    expect(listQueryParams(query, citationQuerySpec)).toEqual({});
    expect(isListNarrowed(parse({ sort: 'source' }))).toBe(false);
  });
});
