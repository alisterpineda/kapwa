import { PedigreeSlotView, TreePersonView } from '../core/models';
import { descendant, spouseCouple } from '../testing/tree';
import { PersonNode, TreeLink, TreeNode, addHeight, addWidth, layoutTree } from './tree-layout';

function slot(number: number, sex = number % 2 === 0 ? 'male' : 'female', parentsBeyond = false): PedigreeSlotView {
  return { number, personId: `p${number}`, sex, moreParents: 0, untrusted: { nameAsWritten: `P${number}` }, parentsBeyond };
}


function slots(...numbers: number[]): Map<number, PedigreeSlotView> {
  return new Map(numbers.map((n) => [n, slot(n)]));
}

/** A partner stacked under a person, named by their ID unless a name is given. */
function partner(personId: string, name = personId): TreePersonView {
  return { personId, sex: 'female', untrusted: { nameAsWritten: name } };
}

/** The line drawn under `key`. */
const linkOf = (links: readonly TreeLink[], key: string) => links.find((l) => l.key === key)!;

const lone = descendant('p1');
const box = (nodes: TreeNode[], key: string) => nodes.find((n) => n.key === key)! as PersonNode;
const middle = (n: TreeNode) => n.y + n.height / 2;

function overlaps(a: TreeNode, b: TreeNode): boolean {
  return a.x < b.x + b.width && b.x < a.x + a.width && a.y < b.y + b.height && b.y < a.y + a.height;
}

interface Stretch {
  upright: boolean;
  /** The x of an upright stretch, the y of a level one. */
  at: number;
  from: number;
  to: number;
}

/** The straight stretches a link draws, and every point its path reaches. */
function walk(path: string): { stretches: Stretch[]; points: { x: number; y: number }[] } {
  const stretches: Stretch[] = [];
  const points: { x: number; y: number }[] = [];
  let x = 0;
  let y = 0;
  for (const [, command, a, b] of path.matchAll(/([MHV])(-?[\d.]+)(?:,(-?[\d.]+))?/g)) {
    if (command === 'M') {
      [x, y] = [Number(a), Number(b)];
    } else if (command === 'H') {
      stretches.push({ upright: false, at: y, from: Math.min(x, Number(a)), to: Math.max(x, Number(a)) });
      x = Number(a);
    } else {
      stretches.push({ upright: true, at: x, from: Math.min(y, Number(a)), to: Math.max(y, Number(a)) });
      y = Number(a);
    }
    points.push({ x, y });
  }
  return { stretches, points };
}

/** Every place a level stretch of one link passes through an upright of another, which reads as a join. */
function crossings(links: readonly TreeLink[]): string[] {
  const found: string[] = [];
  for (const a of links) {
    for (const b of links) {
      if (a === b) {
        continue;
      }
      for (const level of walk(a.path).stretches.filter((s) => !s.upright)) {
        for (const upright of walk(b.path).stretches.filter((s) => s.upright)) {
          if (upright.at > level.from && upright.at < level.to && level.at >= upright.from && level.at <= upright.to) {
            found.push(`${a.key} crosses ${b.key} at ${upright.at},${level.at}`);
          }
        }
      }
    }
  }
  return found;
}

/** The x of a link's upright. */
const spineOf = (link: TreeLink) => walk(link.path).stretches.find((s) => s.upright)!.at;

/** Where a link meets boxes: every point it reaches off its upright, sorted. */
function ends(link: TreeLink): string[] {
  const spine = spineOf(link);
  return walk(link.path).points.filter((p) => p.x !== spine).map((p) => `${p.x},${p.y}`).sort();
}

const leftMiddle = (n: TreeNode) => `${n.x},${middle(n)}`;
const rightMiddle = (n: TreeNode) => `${n.x + n.width},${middle(n)}`;

describe('layoutTree', () => {
  it('puts parents right of their child, the father above the mother', () => {
    const { nodes } = layoutTree(slots(1, 2, 3, 4, 5), lone, true);
    const root = box(nodes, 'root');
    const father = box(nodes, 'up:2');
    const mother = box(nodes, 'up:3');
    expect(father.x).toBeGreaterThan(root.x + root.width);
    expect(mother.x).toBe(father.x);
    expect(middle(father)).toBeLessThan(middle(root));
    expect(middle(mother)).toBeGreaterThan(middle(root));
    expect(box(nodes, 'up:4').x).toBeGreaterThan(father.x + father.width);
    expect(father.name).toBe('Father of P1: P2');
  });

  it('puts one small button level with a person who has no parents, and none where parents are recorded but not drawn', () => {
    const chart = slots(1, 2, 3);
    chart.set(3, slot(3, 'female', true));
    const { nodes, links } = layoutTree(chart, lone, true);
    const adds = nodes.filter((n) => n.kind === 'add');
    expect(adds.map((n) => (n.kind === 'add' ? n.action.label : ''))).toEqual(['Add parents']);
    const [add] = adds;
    const father = box(nodes, 'up:2');
    expect([add.width, add.height]).toEqual([addWidth, addHeight]);
    expect(add.x).toBeGreaterThan(father.x + father.width);
    expect(middle(add)).toBe(middle(father));
    expect(links.filter((l) => l.missing).map((l) => l.key)).toEqual(['add:4']);
    expect(box(nodes, 'up:3').toggles).toEqual([{ direction: 'up', open: false, x: 280, y: 40 }]);
  });

  it('offers no add buttons to someone who cannot edit', () => {
    const { nodes, links } = layoutTree(slots(1, 2), lone, false);
    expect(nodes.some((n) => n.kind === 'add')).toBe(false);
    expect(links.some((l) => l.missing)).toBe(false);
  });

  it("stacks each family's other parent under the person and hangs the children from it", () => {
    const person = (personId: string) => partner(personId, personId.toUpperCase());
    const root = descendant('p1', [
      { ...spouseCouple, coParents: [person('w1')], children: [descendant('a'), descendant('b', [], true)] },
      { kind: 'coParents', coParents: [person('x'), person('y')], children: [descendant('c')] },
      { kind: 'unrecorded', coParents: [], children: [descendant('d')] },
    ]);
    const { nodes, links } = layoutTree(slots(1, 2, 3), root, true);
    const rootBox = box(nodes, 'root');
    const stack = ['partner:0.0.0', 'partner:0.1.0', 'partner:0.1.1', 'unrecorded:0.2'].map((key) => nodes.find((n) => n.key === key)!);
    let above: TreeNode = rootBox;
    for (const n of stack) {
      expect(n.x, n.key).toBe(rootBox.x);
      expect(n.y, n.key).toBeGreaterThanOrEqual(above.y + above.height);
      expect(n.height, n.key).toBeLessThan(rootBox.height);
      above = n;
    }
    expect(stack.slice(0, 3).map((n) => (n as PersonNode).relation)).toEqual(['Spouse of p1', 'Co-parent with p1', 'Co-parent with p1']);
    expect(stack[3].kind).toBe('unrecorded');

    const a = box(nodes, 'down:0.0.0');
    expect(rootBox.x - a.x).toBe(box(nodes, 'up:2').x - rootBox.x);
    const family = (key: string) => linkOf(links, key);
    const child = (key: string) => rightMiddle(box(nodes, key));
    expect(ends(family('family:0.0'))).toEqual([leftMiddle(stack[0]), child('down:0.0.0'), child('down:0.0.1')].sort());
    expect(ends(family('family:0.1'))).toEqual([leftMiddle(stack[1]), leftMiddle(stack[2]), child('down:0.1.0')].sort());
    expect(ends(family('family:0.2'))).toEqual([leftMiddle(stack[3]), child('down:0.2.0')].sort());
    // Each family's upright stands apart in the gap, the first nearest the children.
    const spines = ['family:0.0', 'family:0.1', 'family:0.2'].map((key) => spineOf(family(key)));
    expect(spines[0]).toBeGreaterThan(a.x + a.width);
    expect(spines[1]).toBeGreaterThan(spines[0]);
    expect(spines[2]).toBeGreaterThan(spines[1]);
    expect(spines[2]).toBeLessThan(rootBox.x);

    expect(a.name).toBe('Child of p1: a');
    expect(box(nodes, 'partner:0.0.0').name).toBe('Spouse of p1: W1');
    expect(box(nodes, 'down:0.0.1').toggles).toEqual([{ direction: 'down', open: false, x: -24, y: 40 }]);
  });

  it("joins a lone family's children to the person as well as to the other parent", () => {
    const wife = partner('w1', 'W1');
    const root = descendant('p1', [
      { ...spouseCouple, coParents: [wife], children: [descendant('a', [{ kind: 'unrecorded', coParents: [], children: [descendant('a1')] }]), descendant('b')] },
    ]);
    const { nodes, links } = layoutTree(slots(1), root, true);
    const family = (key: string) => linkOf(links, key);
    const a = box(nodes, 'down:0.0.0');
    expect(ends(family('family:0.0'))).toEqual(
      [leftMiddle(box(nodes, 'root')), leftMiddle(box(nodes, 'partner:0.0.0')), rightMiddle(a), rightMiddle(box(nodes, 'down:0.0.1'))].sort(),
    );
    expect(ends(family('family:0.0.0.0'))).toEqual(
      [leftMiddle(a), leftMiddle(nodes.find((n) => n.key === 'unrecorded:0.0.0.0')!), rightMiddle(box(nodes, 'down:0.0.0.0.0'))].sort(),
    );
    expect(links.filter((l) => l.key.startsWith('family:'))).toHaveLength(2);
  });

  it('draws one line from a person to their parents, and a dashed one from its fork to a missing parent', () => {
    const { nodes, links } = layoutTree(slots(1, 2, 3, 4), lone, true);
    const line = (key: string) => linkOf(links, key);
    expect(ends(line('up:1'))).toEqual([rightMiddle(box(nodes, 'root')), leftMiddle(box(nodes, 'up:2')), leftMiddle(box(nodes, 'up:3'))].sort());
    expect(ends(line('up:2'))).toEqual([rightMiddle(box(nodes, 'up:2')), leftMiddle(box(nodes, 'up:4'))].sort());
    // The father's line already runs from the person, so the missing mother's starts at its fork.
    const add = nodes.find((n) => n.key === 'add:5')!;
    expect(ends(line('add:5'))).toEqual([leftMiddle(add)]);
    expect(walk(line('add:5').path).points[0]).toEqual({ x: spineOf(line('up:2')), y: middle(box(nodes, 'up:2')) });
    // With no parent drawn, the dashed line runs from the person.
    expect(ends(line('add:6'))).toEqual([rightMiddle(box(nodes, 'up:3')), leftMiddle(nodes.find((n) => n.key === 'add:6')!)].sort());
  });

  it("centres each family's children on the boxes their lines join, not on the stacks under them", () => {
    const married = (id: string, children: ReturnType<typeof descendant>[]) =>
      descendant(id, [{ ...spouseCouple, coParents: [partner(`${id}w`)], children }]);
    const root = descendant('p1', [
      { ...spouseCouple, coParents: [partner('w1')], children: [descendant('a'), married('b', [descendant('b1')]), married('c', [])] },
    ]);
    const { nodes } = layoutTree(slots(1), root, true);
    const halfway = (...keys: string[]) => (middle(box(nodes, keys[0])) + middle(box(nodes, keys[keys.length - 1]))) / 2;
    expect(halfway('down:0.0.0', 'down:0.0.2')).toBeCloseTo(halfway('root', 'partner:0.0.0'));
    expect(middle(box(nodes, 'down:0.0.1.0.0'))).toBeCloseTo(halfway('down:0.0.1', 'partner:0.0.1.0.0'));

    // With several families, the children are centred between the first and the last family's boxes.
    const twice = descendant('p1', [
      { ...spouseCouple, coParents: [partner('w1')], children: [descendant('a')] },
      { ...spouseCouple, coParents: [partner('w2')], children: [] },
      { ...spouseCouple, coParents: [partner('w3')], children: [descendant('c')] },
    ]);
    const spread = layoutTree(slots(1), twice, true).nodes;
    const middleOf = (key: string) => middle(box(spread, key));
    expect((middleOf('down:0.0.0') + middleOf('down:0.2.0')) / 2).toBeCloseTo((middleOf('partner:0.0.0') + middleOf('partner:0.2.0')) / 2);
  });

  it('keeps every box apart when one branch is opened far deeper than the rest', () => {
    const numbers = [1, 2, 3, 4, 5, 6, 7];
    for (let n = 8; n < 256; n *= 2) {
      numbers.push(n, n + 1);
    }
    const deepChildren = descendant('p1', [
      { kind: 'unrecorded', coParents: [], children: [descendant('a', [{ kind: 'unrecorded', coParents: [], children: [descendant('a1'), descendant('a2')] }]), descendant('b')] },
    ]);
    const many = (id: string, marriages: number) =>
      descendant(id, Array.from({ length: marriages }, (_, i) => ({
        ...spouseCouple,
        coParents: [partner(`${id}w${i}`)],
        children: [descendant(`${id}c${i}`)],
      })));
    deepChildren.families.push({ kind: 'unrecorded', coParents: [], children: [many('m3', 3), many('m2', 2)] });
    const pair = [partner('s1'), partner('s2')];
    deepChildren.families.push({
      kind: 'coParents',
      coParents: pair,
      children: [descendant('s', [{ kind: 'coParents', coParents: pair, children: [many('s1', 2), descendant('s2')] }]), descendant('t')],
    });
    const { nodes, links, width, height } = layoutTree(slots(...numbers), deepChildren, true);
    for (let i = 0; i < nodes.length; i++) {
      for (let j = i + 1; j < nodes.length; j++) {
        expect(overlaps(nodes[i], nodes[j]), `${nodes[i].key} and ${nodes[j].key}`).toBe(false);
      }
    }
    // No stretch of line is drawn twice, within one line or across two.
    const stretches = links.flatMap((link) => walk(link.path).stretches.map((stretch) => ({ ...stretch, key: link.key })));
    for (let i = 0; i < stretches.length; i++) {
      for (let j = i + 1; j < stretches.length; j++) {
        const [s, t] = [stretches[i], stretches[j]];
        const shared = s.upright === t.upright && s.at === t.at ? Math.min(s.to, t.to) - Math.max(s.from, t.from) : 0;
        expect(shared, `${s.key} and ${t.key}`).toBeLessThanOrEqual(0);
      }
    }
    expect(crossings(links)).toEqual([]);
    expect(nodes.every((n) => n.x >= 0 && n.y >= 0 && n.x + n.width <= width && n.y + n.height <= height)).toBe(true);
  });

  it("stands a person's families' uprights so that no family's line crosses another's", () => {
    const children = (id: string, count: number) => Array.from({ length: count }, (_, i) => descendant(`${id}${i}`));
    const shapes = [
      // A later family's children reach above the earlier one's box.
      [1, 3],
      // An earlier family's children reach below the later one's box.
      [3, 1],
      [1, 3, 1],
      [2, 0, 4, 1],
      [4, 1, 1, 4],
    ];
    for (const counts of shapes) {
      const root = descendant(
        'p1',
        counts.map((count, f) => ({ ...spouseCouple, coParents: [partner(`w${f}`)], children: children(`c${f}_`, count) })),
      );
      const { links } = layoutTree(slots(1), root, true);
      expect(crossings(links), counts.join(',')).toEqual([]);
    }
  });

  it('joins a closed toggle to its box with a short line, and leaves room for the toggles past the outermost boxes', () => {
    const closed = new Map([[1, slot(1)], [2, slot(2, 'male', true)], [3, slot(3)]]);
    const { nodes, links, width } = layoutTree(closed, descendant('p1', [], true), false);
    const father = box(nodes, 'up:2');
    const root = box(nodes, 'root');
    expect(linkOf(links, 'toggle:up:2:up').path).toBe(`M${father.x + father.width},${middle(father)}H${father.x + father.width + 24}`);
    expect(linkOf(links, 'toggle:root:down').path).toBe(`M${root.x},${middle(root)}H${root.x - 24}`);
    // The root's own toggle upward is open, on the line to its parents, so it gets none.
    expect(links.some((l) => l.key === 'toggle:root:up')).toBe(false);
    // Each outermost toggle is centred 24 from its box and 28 wide, inside the chart's padding of 32.
    expect(root.x).toBe(32 + 24 + 14);
    expect(width).toBe(father.x + father.width + 24 + 14 + 32);
    expect(root.toggles.map((t) => `${t.direction}:${t.x},${t.y}`)).toEqual(['up:280,40', 'down:-24,40']);
  });

  it("stands an open toggle downward where the children's line leaves the one joining the person and their partner", () => {
    const family = { ...spouseCouple, coParents: [partner('w')], children: [descendant('c')] };
    const { nodes, links } = layoutTree(slots(1), descendant('p1', [family], true), false);
    const root = box(nodes, 'root');
    const wife = box(nodes, 'partner:0.0.0');
    const toggle = root.toggles.find((t) => t.direction === 'down')!;
    expect(root.y + toggle.y).toBe((middle(root) + middle(wife)) / 2);
    expect(root.y + toggle.y).toBe(middle(box(nodes, 'down:0.0.0')));
    expect(spineOf(linkOf(links, 'family:0.0'))).toBe(root.x - 24);
    expect(links.some((l) => l.key === 'toggle:root:down')).toBe(false);
  });

  it('lists nodes as the page reads them: root, ancestors by slot, then descendants depth first', () => {
    const root = descendant('p1', [{ kind: 'unrecorded', coParents: [], children: [descendant('a')] }]);
    const { nodes } = layoutTree(slots(1, 3, 2), root, true);
    expect(nodes.map((n) => n.key)).toEqual(['root', 'up:2', 'up:3', 'add:4', 'add:6', 'unrecorded:0.0', 'down:0.0.0']);
  });
});
