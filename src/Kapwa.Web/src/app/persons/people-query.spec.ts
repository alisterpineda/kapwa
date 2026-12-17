import { convertToParamMap } from '@angular/router';
import { isNarrowed, parsePeopleQuery, peopleQueryParams } from './people-query';

const parse = (params: Record<string, string | string[]>) => parsePeopleQuery(convertToParamMap(params));

describe('people query', () => {
  it('reads every part of the address and writes it back the same', () => {
    const params = {
      q: 'reyes',
      sex: 'male,female',
      status: 'living',
      'surname.not': ['Cruz', 'Bautista'],
      born: 'between:1850-1900',
      died: 'unknown',
      unsourced: 'has',
      sort: 'born',
      dir: 'desc',
      page: '3',
    };
    const query = parse(params);
    expect(query.filters).toEqual([
      { kind: 'surname', mode: 'pick', op: 'none', values: ['Cruz', 'Bautista'] },
      { kind: 'born', mode: 'year', op: 'between', from: 1850, to: 1900 },
      { kind: 'died', mode: 'year', op: 'unknown', from: null, to: null },
      { kind: 'unsourced', mode: 'presence', op: 'has' },
    ]);
    expect(peopleQueryParams(query)).toEqual(params);
    expect(isNarrowed(query)).toBe(true);
  });

  it('leaves out what it cannot read, and the defaults', () => {
    const query = parse({ sex: 'male,alien', born: 'between:1900-1850', died: 'before:x', parents: 'maybe', sort: 'shoe', dir: 'up', page: '-1' });
    expect(query).toEqual({ q: '', sex: ['male'], status: [], filters: [], sort: 'added', dir: 'desc', page: 1 });
    expect(peopleQueryParams(query)).toEqual({ sex: 'male' });
    expect(peopleQueryParams(parse({ sort: 'added', dir: 'desc' }))).toEqual({});
    expect(isNarrowed(parse({ sort: 'name' }))).toBe(false);
  });

  it('leaves out life status for a reader who does not see it', () => {
    const params = convertToParamMap({ status: 'living', sort: 'status', dir: 'asc', sex: 'male' });
    expect(parsePeopleQuery(params, false)).toEqual({ q: '', sex: ['male'], status: [], filters: [], sort: 'added', dir: 'asc', page: 1 });
    expect(parsePeopleQuery(params, true)).toMatchObject({ status: ['living'], sort: 'status' });
  });

  it('writes the direction only when it is not the column’s first', () => {
    expect(peopleQueryParams(parse({ sort: 'name' }))).toEqual({ sort: 'name' });
    expect(peopleQueryParams(parse({ sort: 'name', dir: 'desc' }))).toEqual({ sort: 'name', dir: 'desc' });
    expect(peopleQueryParams(parse({ sort: 'added', dir: 'asc' }))).toEqual({ sort: 'added', dir: 'asc' });
  });

  it('keeps a filter that is not filled in out of the address', () => {
    const query = { ...parse({}), filters: [{ kind: 'born' as const, mode: 'year' as const, op: 'between' as const, from: 1900, to: null }] };
    expect(peopleQueryParams(query)).toEqual({});
  });
});
