import { vi } from 'vitest';
import { Subject, of, throwError } from 'rxjs';
import { DescendantsView, PedigreeSlotView, PedigreeView } from '../core/models';
import { descendant, spouseCouple } from '../testing/tree';
import {
  TreeCharts,
  ancestorsToRead,
  canExpandUp,
  descendantsToRead,
  firstOpenDown,
  firstOpenUp,
  formatIds,
  generationOf,
  graftAncestors,
  graftDescendants,
  graftedNumber,
  parseIds,
} from './tree-data';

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
  // x is the root's father and, again, the father of the root's mother; both times at the end of what was read.
  const root: PedigreeView = { rootPersonId: 'r', slots: [slot(1, 'r'), slot(2, 'x', true), slot(3, 'm'), slot(7, 'x', true)] };
  const xChart: PedigreeView = { rootPersonId: 'x', slots: [slot(1, 'x'), slot(2, 'xf'), slot(3, 'xm', true)] };
  const drawn = (slots: Map<number, PedigreeSlotView>) => [...slots].map(([n, s]) => `${n}:${s.personId}${s.parentsBeyond ? '+' : ''}`);

  it('draws the parents of open people only, marking a closed person who has parents', () => {
    expect(drawn(graftAncestors(root, new Map(), new Set()))).toEqual(['1:r+']);
    expect(drawn(graftAncestors(root, new Map(), new Set(['r'])))).toEqual(['1:r', '2:x+', '3:m+']);
    expect(drawn(graftAncestors(root, new Map(), new Set(['r', 'm'])))).toEqual(['1:r', '2:x+', '3:m', '7:x+']);
  });

  it('leaves a person at the end of a read closed until they are open and their chart is read', () => {
    expect(drawn(graftAncestors(root, new Map([['x', xChart]]), new Set(['r'])))).toEqual(['1:r', '2:x+', '3:m+']);
    expect(drawn(graftAncestors(root, new Map(), new Set(['r', 'x'])))).toEqual(['1:r', '2:x+', '3:m+']);
  });

  it('grafts an open person’s chart under every slot where they sit, and so on up', () => {
    const xmChart: PedigreeView = { rootPersonId: 'xm', slots: [slot(1, 'xm'), slot(3, 'deep')] };
    const charts = new Map([['x', xChart], ['xm', xmChart]]);
    expect(drawn(graftAncestors(root, charts, new Set(['r', 'm', 'x', 'xm'])))).toEqual([
      '1:r', '2:x', '3:m', '4:xf', '5:xm', '7:x', '11:deep', '14:xf', '15:xm', '31:deep',
    ]);
  });

  it('hides everyone above a closed person, and keeps who is open there for when they open again', () => {
    const charts = new Map([['x', xChart]]);
    expect(drawn(graftAncestors(root, charts, new Set(['m', 'x'])))).toEqual(['1:r+']);
    expect(drawn(graftAncestors(root, charts, new Set(['r', 'm', 'x'])))).toEqual(['1:r', '2:x', '3:m', '4:xf', '5:xm+', '7:x', '14:xf', '15:xm+']);
  });
});

describe('ancestorsToRead', () => {
  it('reads the open people at the end of a read and those no chart holds, once', () => {
    const root: PedigreeView = { rootPersonId: 'r', slots: [slot(1, 'r'), slot(2, 'f'), slot(3, 'm'), slot(4, 'x', true), slot(5, 'y')] };
    expect(ancestorsToRead(root, new Map(), ['r', 'f', 'm', 'y'])).toEqual([]);
    expect(ancestorsToRead(root, new Map(), ['r', 'x', 'far'])).toEqual(['x', 'far']);
    const xChart: PedigreeView = { rootPersonId: 'x', slots: [slot(1, 'x'), slot(2, 'far', true)] };
    expect(ancestorsToRead(root, new Map([['x', xChart]]), ['r', 'x', 'far'])).toEqual(['far']);
  });
});

describe('graftDescendants', () => {
  const root = descendant('r', [{ kind: 'unrecorded', coParents: [], children: [descendant('c', [], true), descendant('d')] }]);
  const chart: DescendantsView = { rootPersonId: 'c', root: descendant('c', [{ kind: 'unrecorded', coParents: [], children: [descendant('g')] }]) };
  const charts = new Map([['c', chart]]);

  it('puts an open person’s families under them and marks everyone with children as having them', () => {
    const closed = graftDescendants(root, charts, new Set(['r']));
    expect(closed.childrenBeyond).toBe(true);
    expect(closed.families[0].children.map((c) => `${c.person.personId}:${c.childrenBeyond}:${c.families.length}`)).toEqual(['c:true:0', 'd:false:0']);
    const open = graftDescendants(root, charts, new Set(['r', 'c']));
    const c = open.families[0].children[0];
    expect(c.childrenBeyond).toBe(true);
    expect(c.families[0].children.map((g) => g.person.personId)).toEqual(['g']);
    expect(graftDescendants(root, new Map(), new Set(['r', 'c'])).families[0].children[0].families).toEqual([]);
  });

  it('hides a closed person’s families, and keeps who is open below for when they open again', () => {
    const closed = graftDescendants(root, charts, new Set(['c']));
    expect(closed.families).toEqual([]);
    expect(closed.childrenBeyond).toBe(true);
  });

  it('keeps the families of a person with no children, who has no branch to close', () => {
    const childless = descendant('r', [{ ...spouseCouple, coParents: [descendant('w').person], children: [] }]);
    const drawn = graftDescendants(childless, new Map(), new Set());
    expect(drawn.families.length).toBe(1);
    expect(drawn.childrenBeyond).toBe(false);
  });
});

describe('descendantsToRead', () => {
  it('reads the open people whose children no read reached, once', () => {
    const root = descendant('r', [{ kind: 'unrecorded', coParents: [], children: [descendant('c', [], true), descendant('d')] }]);
    expect(descendantsToRead(root, new Map(), ['r', 'd'])).toEqual([]);
    expect(descendantsToRead(root, new Map(), ['r', 'c', 'far'])).toEqual(['c', 'far']);
    const chart: DescendantsView = { rootPersonId: 'c', root: descendant('c', [{ kind: 'unrecorded', coParents: [], children: [descendant('far', [], true)] }]) };
    expect(descendantsToRead(root, new Map([['c', chart]]), ['r', 'c', 'far'])).toEqual(['far']);
  });
});

describe('the first draw', () => {
  it('opens the root and their parents upward, and the root downward', () => {
    const root: PedigreeView = { rootPersonId: 'r', slots: [slot(3, 'm'), slot(1, 'r'), slot(2, 'f'), slot(4, 'g', true)] };
    expect(firstOpenUp(root)).toEqual(['r', 'f', 'm']);
    expect(firstOpenUp({ rootPersonId: 'r', slots: [slot(1, 'r')] })).toEqual(['r']);
    expect(firstOpenDown({ rootPersonId: 'r', root: descendant('r') })).toEqual(['r']);
  });
});

describe('ids in the query', () => {
  it('parses and formats comma-separated person IDs', () => {
    expect(parseIds(' a,b,,a ')).toEqual(['a', 'b']);
    expect(parseIds(null)).toEqual([]);
    expect(formatIds(['a', 'b'])).toBe('a,b');
    expect(formatIds([])).toBe('');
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

  it('reads the charts it holds again on refresh, keeping each drawn until the new one arrives', () => {
    const answers = new Subject<DescendantsView>();
    const fetchDown = vi.fn(() => answers.asObservable());
    const charts = new TreeCharts(() => of({ rootPersonId: 'x', slots: [] }), fetchDown);
    charts.want(['x', 'gone'], ['c']);
    answers.next({ rootPersonId: 'c', root: descendant('c') });
    expect(charts.descendants().get('c')?.root.families).toEqual([]);

    // Someone open whose chart was never read is not read here: `want` reads them when their chart is needed.
    charts.refresh(['x'], ['c', 'unread']);
    expect(fetchDown).toHaveBeenCalledTimes(2);
    expect(charts.descendants().has('c')).toBe(true);
    expect(charts.ancestors().has('gone')).toBe(false);
    answers.next({ rootPersonId: 'c', root: descendant('c', [{ kind: 'unrecorded', coParents: [], children: [descendant('g')] }]) });
    expect(charts.descendants().get('c')?.root.families.length).toBe(1);
  });
});
