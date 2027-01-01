import { vi } from 'vitest';
import { Subject, of, throwError } from 'rxjs';
import { DescendantView, DescendantsView, PedigreeSlotView, PedigreeView, TreePersonView, TreeSiblingsView } from '../core/models';
import { descendant, spouseCouple, throughMatch } from '../testing/tree';
import {
  TreeCharts,
  ancestorsToRead,
  canExpandUp,
  descendantsToRead,
  familyKey,
  firstOpenDown,
  firstOpenUp,
  formatIds,
  generationOf,
  graftAncestors,
  graftDescendants,
  graftedNumber,
  offersSiblings,
  parseIds,
  treeSiblingRows,
  siblingsToRead,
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

  it('hides the children of a closed family of someone with several, and keeps the other parent', () => {
    const family = (coParents: string[], ...children: string[]) => ({ kind: 'coParents' as const, coParents: coParents.map(person), children: children.map((id) => descendant(id)) });
    const several = descendant('r', [family(['w'], 'a', 'b'), { ...family([], 'c'), kind: 'unrecorded' }, family(['x', 'y'], 'd'), family(['z'])]);
    expect(several.families.map((f) => familyKey(several.person, f))).toEqual(['r.w', 'r', 'r.x.y', 'r.z']);
    const drawn = (closed: string[]) =>
      graftDescendants(several, new Map(), new Set(['r']), new Set(closed)).families.map((f) => `${f.children.map((c) => c.person.personId).join('')}${f.closed ? '-' : ''}`);
    expect(drawn([])).toEqual(['ab', 'c', 'd', '']);
    expect(drawn(['r.w'])).toEqual(['-', 'c', 'd', '']);
    // A family with no children has none to hide.
    expect(drawn(['r', 'r.x.y', 'r.z'])).toEqual(['ab', '-', '-', '']);
    // An only family opens and closes with the person.
    const one = graftDescendants(descendant('r', [family(['w'], 'a')]), new Map(), new Set(['r']), new Set(['r.w']));
    expect(one.families[0].children.length).toBe(1);
  });

  it('keeps apart two families with the same other parent', () => {
    const own = { kind: 'coParents' as const, coParents: [person('w')], children: [descendant('a')] };
    const both = descendant('r', [own, { ...own, children: [descendant('b')], throughMatch: throughMatch('q') }]);
    expect(both.families.map((f) => familyKey(both.person, f))).toEqual(['r.w', 'q.w']);
    const drawn = graftDescendants(both, new Map(), new Set(['r']), new Set(['q.w']));
    expect(drawn.families.map((f) => f.children.length)).toEqual([1, 0]);
  });

  it('keeps the families of a person with no children, who has no branch to close', () => {
    const childless = descendant('r', [{ ...spouseCouple, coParents: [descendant('w').person], children: [] }]);
    const drawn = graftDescendants(childless, new Map(), new Set());
    expect(drawn.families.length).toBe(1);
    expect(drawn.childrenBeyond).toBe(false);
  });
});

describe('a tree with a loop', () => {
  // r is a parent of a, who is a parent of r. Every chart is read and everyone is open.
  const open = new Set(['r', 'a']);
  const loop = (personId: string, child: string) => descendant(personId, [{ ...spouseCouple, coParents: [], children: [descendant(child, [], true)] }], true);

  it('draws a person in a loop once more and stops, below and above', () => {
    const charts = new Map<string, DescendantsView>([
      ['r', { rootPersonId: 'r', root: loop('r', 'a') }],
      ['a', { rootPersonId: 'a', root: loop('a', 'r') }],
    ]);
    const below = graftDescendants(loop('r', 'a'), charts, open);
    const a = below.families[0].children[0];
    const again = a.families[0].children[0];
    expect([below.person.personId, a.person.personId, again.person.personId]).toEqual(['r', 'a', 'r']);
    expect(again.families).toEqual([]);
    expect(again.childrenBeyond).toBe(false);

    const root: PedigreeView = { rootPersonId: 'r', slots: [slot(1, 'r'), slot(2, 'a'), slot(4, 'r', true)] };
    const upCharts = new Map<string, PedigreeView>([
      ['r', { rootPersonId: 'r', slots: [slot(1, 'r'), slot(2, 'a', true)] }],
      ['a', { rootPersonId: 'a', slots: [slot(1, 'a'), slot(2, 'r', true)] }],
    ]);
    const above = graftAncestors(root, upCharts, open);
    expect([...above].map(([n, s]) => [n, s.personId])).toEqual([[1, 'r'], [2, 'a'], [4, 'r']]);
    expect(above.get(4)).toMatchObject({ repeated: true, parentsBeyond: false });
    expect(above.get(1)!.repeated).toBeUndefined();
    expect(above.get(2)!.repeated).toBeUndefined();
  });

  it('draws a person on two separate lines in full on both', () => {
    const family = (children: DescendantView[]) => [{ ...spouseCouple, coParents: [], children }];
    const grandchild = descendant('g', family([descendant('gg')]), true);
    const below = graftDescendants(
      descendant('r', family([descendant('c1', family([grandchild]), true), descendant('c2', family([grandchild]), true)]), true),
      new Map(),
      new Set(['r', 'c1', 'c2', 'g']),
    );
    expect(below.families[0].children.map((c) => c.families[0].children[0])).toEqual([grandchild, grandchild]);

    const root: PedigreeView = {
      rootPersonId: 'r',
      slots: [slot(1, 'r'), slot(2, 'f'), slot(3, 'm'), slot(4, 'x'), slot(6, 'x'), slot(8, 'xf'), slot(12, 'xf')],
    };
    const above = graftAncestors(root, new Map(), new Set(['r', 'f', 'm', 'x']));
    expect([...above.keys()]).toEqual([1, 2, 3, 4, 6, 8, 12]);
    expect([...above.values()].some((s) => s.repeated)).toBe(false);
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

function person(personId: string): TreePersonView {
  return { personId, sex: 'male', untrusted: { nameAsWritten: personId } };
}

describe('siblings', () => {
  const drawn = new Map<number, PedigreeSlotView>([
    [1, { ...slot(1, 'r'), siblings: 2 }],
    [2, { ...slot(2, 'f'), siblings: 3 }],
    [3, { ...slot(3, 'm'), siblings: 0 }],
    [6, slot(6, 'mf')],
  ]);

  it('are offered by a person who has some once a parent of theirs is drawn', () => {
    expect(offersSiblings(drawn.get(1)!, drawn)).toBe(true);
    // The father has siblings and no parent drawn; the mother has a parent drawn and no siblings.
    expect(offersSiblings(drawn.get(2)!, drawn)).toBe(false);
    expect(offersSiblings(drawn.get(3)!, drawn)).toBe(false);
    expect(offersSiblings(drawn.get(6)!, drawn)).toBe(false);
  });

  it('are read for the open people who offer them, each once', () => {
    expect(siblingsToRead(drawn, new Set(['r', 'f', 'm', 'gone']))).toEqual(['r']);
    expect(siblingsToRead(new Map([...drawn, [5, { ...slot(5, 'r'), siblings: 2 }], [10, slot(10, 'x')]]), new Set(['r']))).toEqual(['r']);
    expect(siblingsToRead(drawn, new Set())).toEqual([]);
  });

  it('are drawn as the others among the children read, in birth order, once read', () => {
    const charts = new Map<string, TreeSiblingsView>([
      ['r', { personId: 'r', children: [person('a'), person('r'), person('b'), person('c')] }],
      ['f', { personId: 'f', children: [person('f'), person('z')] }],
    ]);
    const rows = treeSiblingRows(drawn, charts, new Set(['r', 'f']));
    expect([...rows.keys()]).toEqual(['r']);
    expect(rows.get('r')!.map((p) => p.personId)).toEqual(['a', 'b', 'c']);
    // Not read yet, closed, or read since someone removed the last sibling: no rows.
    expect(treeSiblingRows(drawn, new Map(), new Set(['r'])).size).toBe(0);
    expect(treeSiblingRows(drawn, charts, new Set()).size).toBe(0);
    expect(treeSiblingRows(drawn, new Map([['r', { personId: 'r', children: [person('r')] }]]), new Set(['r'])).size).toBe(0);
  });
});

describe('TreeCharts', () => {
  it('reads each expansion once, keeps what it read, and remembers failures until cleared', () => {
    const upAnswer = new Subject<PedigreeView>();
    const fetchUp = vi.fn(() => upAnswer.asObservable());
    const fetchDown = vi.fn((id: string) => (id === 'bad' ? throwError(() => new Error('no')) : of({ rootPersonId: id, root: descendant(id) })));
    const siblingsAnswer = new Subject<TreeSiblingsView>();
    const fetchSiblings = vi.fn(() => siblingsAnswer.asObservable());
    const charts = new TreeCharts(fetchUp, fetchDown, fetchSiblings);

    charts.want(['x'], ['c', 'bad'], ['x']);
    charts.want(['x'], ['c', 'bad'], ['x']);
    expect(fetchUp).toHaveBeenCalledTimes(1);
    expect(fetchDown).toHaveBeenCalledTimes(2);
    expect(fetchSiblings).toHaveBeenCalledTimes(1);
    expect([...charts.pending()]).toEqual(['up:x', 'siblings:x']);
    siblingsAnswer.next({ personId: 'x', children: [person('x'), person('y')] });
    expect(charts.siblings().get('x')?.children.length).toBe(2);
    expect([...charts.pending()]).toEqual(['up:x']);
    expect([...charts.failed()]).toEqual(['down:bad']);
    expect(charts.descendants().has('c')).toBe(true);

    upAnswer.next({ rootPersonId: 'x', slots: [slot(1, 'x')] });
    expect(charts.ancestors().has('x')).toBe(true);
    expect(charts.pending().size).toBe(0);

    charts.clear();
    expect(charts.ancestors().size).toBe(0);
    expect(charts.siblings().size).toBe(0);
    expect(charts.failed().size).toBe(0);
    charts.want([], ['bad'], []);
    expect(fetchDown).toHaveBeenCalledTimes(3);
  });

  it('reads the charts it holds again on refresh, keeping each drawn until the new one arrives', () => {
    const answers = new Subject<DescendantsView>();
    const fetchDown = vi.fn(() => answers.asObservable());
    const fetchSiblings = vi.fn((id: string) => of({ personId: id, children: [person(id)] }));
    const charts = new TreeCharts(() => of({ rootPersonId: 'x', slots: [] }), fetchDown, fetchSiblings);
    charts.want(['x', 'gone'], ['c'], ['x', 'gone']);
    answers.next({ rootPersonId: 'c', root: descendant('c') });
    expect(charts.descendants().get('c')?.root.families).toEqual([]);

    // Someone open whose chart was never read is not read here: `want` reads them when their chart is needed.
    charts.refresh(['x'], ['c', 'unread'], ['x', 'unread']);
    expect(fetchDown).toHaveBeenCalledTimes(2);
    expect(fetchSiblings.mock.calls.map(([id]) => id)).toEqual(['x', 'gone', 'x']);
    expect([...charts.siblings().keys()]).toEqual(['x']);
    expect(charts.descendants().has('c')).toBe(true);
    expect(charts.ancestors().has('gone')).toBe(false);
    answers.next({ rootPersonId: 'c', root: descendant('c', [{ kind: 'unrecorded', coParents: [], children: [descendant('g')] }]) });
    expect(charts.descendants().get('c')?.root.families.length).toBe(1);
  });
});
