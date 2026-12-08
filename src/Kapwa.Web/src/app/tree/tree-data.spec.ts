import { vi } from 'vitest';
import { Subject, of, throwError } from 'rxjs';
import { DescendantsView, PedigreeSlotView, PedigreeView } from '../core/models';
import { descendant } from '../testing/tree';
import { TreeCharts, canExpandUp, formatIds, generationOf, graftAncestors, graftDescendants, graftedNumber, parentsRead, parseIds } from './tree-data';

function slot(number: number, personId: string, parentsBeyond = false): PedigreeSlotView {
  return { number, personId, sex: 'male', moreParents: 0, untrusted: { nameAsWritten: personId }, parentsBeyond };
}


describe('generationOf', () => {
  it('counts generations exactly, up to the deepest one that may be expanded', () => {
    expect(generationOf(1)).toBe(1);
    expect(generationOf(3)).toBe(2);
    expect(generationOf(2 ** 49 - 1)).toBe(49);
    expect(generationOf(2 ** 50 - 1)).toBe(50);
    expect(generationOf(2 ** 50)).toBe(51);
    expect(canExpandUp(slot(2 ** 50 - 1, 'deep', true))).toBe(true);
    expect(canExpandUp(slot(2 ** 50, 'deeper', true))).toBe(false);
  });
});

describe('graftedNumber', () => {
  it('keeps a slot’s place in its generation under the anchor', () => {
    expect(graftedNumber(8, 1)).toBe(8);
    expect(graftedNumber(8, 2)).toBe(16);
    expect(graftedNumber(8, 3)).toBe(17);
    expect(graftedNumber(8, 5)).toBe(33);
    expect(graftedNumber(5, 7)).toBe(23);
  });
});

describe('graftAncestors', () => {
  const root: PedigreeView = { rootPersonId: 'r', slots: [slot(1, 'r'), slot(2, 'x', true), slot(3, 'm'), slot(7, 'x', true)] };
  const xChart: PedigreeView = { rootPersonId: 'x', slots: [slot(1, 'x'), slot(2, 'xf'), slot(3, 'xm'), slot(5, 'xmf', true)] };

  it('leaves a person closed until they are expanded and their chart is read', () => {
    expect([...graftAncestors(root, new Map([['x', xChart]]), new Set()).keys()]).toEqual([1, 2, 3, 7]);
    expect([...graftAncestors(root, new Map(), new Set(['x'])).keys()]).toEqual([1, 2, 3, 7]);
  });

  it('grafts an expanded person’s chart under every slot where they sit, and so on up', () => {
    const xmfChart: PedigreeView = { rootPersonId: 'xmf', slots: [slot(1, 'xmf'), slot(3, 'deep')] };
    const slots = graftAncestors(root, new Map([['x', xChart], ['xmf', xmfChart]]), new Set(['x', 'xmf']));
    expect([...slots].map(([n, s]) => `${n}:${s.personId}`)).toEqual([
      '1:r', '2:x', '3:m', '7:x', '4:xf', '5:xm', '9:xmf', '14:xf', '15:xm', '29:xmf', '19:deep', '59:deep',
    ]);
  });
});

describe('parentsRead', () => {
  it('is false only at the last generation a chart read', () => {
    const root: PedigreeView = { rootPersonId: 'r', slots: [slot(1, 'r'), slot(2, 'f'), slot(4, 'g'), slot(8, 'x', true), slot(9, 'y')] };
    const xChart: PedigreeView = { rootPersonId: 'x', slots: [slot(1, 'x'), slot(2, 'xf')] };
    const closed = graftAncestors(root, new Map(), new Set());
    expect(parentsRead(4, closed, new Map(), new Set())).toBe(true);
    expect(parentsRead(9, closed, new Map(), new Set())).toBe(false);
    expect(parentsRead(8, closed, new Map(), new Set())).toBe(false);

    const charts = new Map([['x', xChart]]);
    const open = graftAncestors(root, charts, new Set(['x']));
    expect(parentsRead(8, open, charts, new Set(['x']))).toBe(true);
    expect(parentsRead(16, open, charts, new Set(['x']))).toBe(true);
    expect(parentsRead(32, open, charts, new Set(['x']))).toBe(false);
    expect(parentsRead(9, open, charts, new Set(['x']))).toBe(false);
  });
});

describe('graftDescendants', () => {
  it('puts an expanded person’s families under them and keeps them marked as having children', () => {
    const root = descendant('r', [{ kind: 'unrecorded', coParents: [], children: [descendant('c', [], true)] }]);
    const chart: DescendantsView = { rootPersonId: 'c', root: descendant('c', [{ kind: 'unrecorded', coParents: [], children: [descendant('g')] }]) };
    const closed = graftDescendants(root, new Map([['c', chart]]), new Set());
    expect(closed.families[0].children[0].families).toEqual([]);
    const open = graftDescendants(root, new Map([['c', chart]]), new Set(['c']));
    const c = open.families[0].children[0];
    expect(c.childrenBeyond).toBe(true);
    expect(c.families[0].children.map((g) => g.person.personId)).toEqual(['g']);
  });
});

describe('ids in the query', () => {
  it('parses and formats comma-separated person IDs', () => {
    expect(parseIds(' a,b,,a ')).toEqual(['a', 'b']);
    expect(parseIds(null)).toEqual([]);
    expect(formatIds(['a', 'b'])).toBe('a,b');
    expect(formatIds([])).toBeNull();
  });
});

describe('TreeCharts', () => {
  it('reads each expansion once, keeps what it read, and remembers failures until cleared', () => {
    const upAnswer = new Subject<PedigreeView>();
    const fetchUp = vi.fn(() => upAnswer.asObservable());
    const fetchDown = vi.fn((id: string) => (id === 'bad' ? throwError(() => new Error('no')) : of({ rootPersonId: id, root: descendant(id) })));
    const charts = new TreeCharts(fetchUp, fetchDown);

    charts.want(['x'], ['c', 'bad']);
    charts.want(['x'], ['c', 'bad']);
    expect(fetchUp).toHaveBeenCalledTimes(1);
    expect(fetchDown).toHaveBeenCalledTimes(2);
    expect([...charts.pending()]).toEqual(['up:x']);
    expect([...charts.failed()]).toEqual(['down:bad']);
    expect(charts.descendants().has('c')).toBe(true);

    upAnswer.next({ rootPersonId: 'x', slots: [slot(1, 'x')] });
    expect(charts.ancestors().has('x')).toBe(true);
    expect(charts.pending().size).toBe(0);

    charts.clear();
    expect(charts.ancestors().size).toBe(0);
    expect(charts.failed().size).toBe(0);
    charts.want([], ['bad']);
    expect(fetchDown).toHaveBeenCalledTimes(3);
  });

  it('reads expanded charts again on refresh, keeping each drawn until the new one arrives', () => {
    const answers = new Subject<DescendantsView>();
    const fetchDown = vi.fn(() => answers.asObservable());
    const charts = new TreeCharts(() => of({ rootPersonId: 'x', slots: [] }), fetchDown);
    charts.want(['x', 'gone'], ['c']);
    answers.next({ rootPersonId: 'c', root: descendant('c') });
    expect(charts.descendants().get('c')?.root.families).toEqual([]);

    charts.refresh(['x'], ['c']);
    expect(fetchDown).toHaveBeenCalledTimes(2);
    expect(charts.descendants().has('c')).toBe(true);
    expect(charts.ancestors().has('gone')).toBe(false);
    answers.next({ rootPersonId: 'c', root: descendant('c', [{ kind: 'unrecorded', coParents: [], children: [descendant('g')] }]) });
    expect(charts.descendants().get('c')?.root.families.length).toBe(1);
  });
});
