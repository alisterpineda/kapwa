import { PedigreeSlotView, TreePersonView } from '../core/models';
import { Stretch, walk } from '../testing/line-path';
import { descendant, spouseCouple, throughMatch } from '../testing/tree';
import { PersonNode, TreeBand, TreeLink, TreeNode, layoutTree, narrowSizes, wideSizes } from './tree-layout';

const { boxHeight, rowHeight } = wideSizes;
/** The space between siblings and between partners. */
const rowGap = 20;
/** The space between a box and the siblings toggle. */
const siblingsGap = 14;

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

function overlaps(a: TreeNode | TreeBand, b: TreeNode | TreeBand): boolean {
  return a.x < b.x + b.width && b.x < a.x + a.width && a.y < b.y + b.height && b.y < a.y + a.height;
}

/** The keys of the boxes standing in a band, sorted. */
const inBand = (nodes: readonly TreeNode[], band: TreeBand) => nodes.filter((n) => overlaps(n, band)).map((n) => n.key).sort();

/** The straight stretches of every link, each with its link's key. */
function stretchesOf(links: readonly TreeLink[]): (Stretch & { key: string })[] {
  return links.flatMap(({ key, path }) => walk(path).stretches.map((stretch) => ({ ...stretch, key })));
}

/** Every place a level stretch of one link passes through an upright of another, which reads as a join. */
function crossings(links: readonly TreeLink[]): string[] {
  const all = stretchesOf(links);
  const uprights = all.filter((s) => s.upright);
  return all
    .filter((s) => !s.upright)
    .flatMap((level) =>
      uprights
        .filter((u) => u.key !== level.key && u.at > level.from && u.at < level.to && level.at >= u.from && level.at <= u.to)
        .map((u) => `${level.key} crosses ${u.key} at ${u.at},${level.at}`),
    );
}

/** The x of a link's upright. */
const spineOf = (link: TreeLink) => walk(link.path).stretches.find((s) => s.upright)!.at;

/** Where a link meets boxes: every point it reaches off its upright, sorted. */
function ends(link: TreeLink): string[] {
  const spine = spineOf(link);
  return walk(link.path).points.filter((p) => p.x !== spine).map((p) => `${p.x},${p.y}`).sort();
}

/** The items in groups that share a number, as an x. */
function grouped<T>(items: readonly T[], by: (item: T) => number): T[][] {
  const groups = new Map<number, T[]>();
  for (const item of items) {
    groups.set(by(item), [...(groups.get(by(item)) ?? []), item]);
  }
  return [...groups.values()];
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

  it('puts one button level with a person who has no parents, and none where parents are recorded but not drawn', () => {
    const chart = slots(1, 2, 3);
    chart.set(3, slot(3, 'female', true));
    const { nodes, links } = layoutTree(chart, lone, true);
    const adds = nodes.filter((n) => n.kind === 'add');
    expect(adds.map((n) => (n.kind === 'add' ? n.action.label : ''))).toEqual(['Add parents']);
    const [add] = adds;
    const father = box(nodes, 'up:2');
    expect([add.width, add.height]).toEqual([wideSizes.boxWidth, rowHeight]);
    expect(add.x).toBeGreaterThan(father.x + father.width);
    expect(middle(add)).toBe(middle(father));
    expect(links.filter((l) => l.missing).map((l) => l.key)).toEqual(['add:4']);
    expect(box(nodes, 'up:3').toggles).toMatchObject([{ direction: 'up', open: false, x: 266, y: boxHeight / 2 - 14, width: 28, height: 28 }]);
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
      expect(n.height, n.key).toBe(rootBox.height);
      above = n;
    }
    expect(stack[3].kind).toBe('unrecorded');

    const a = box(nodes, 'down:0.0.0');
    expect(rootBox.x - a.x).toBe(box(nodes, 'up:2').x - rootBox.x);
    const family = (key: string) => linkOf(links, key);
    const child = (key: string) => rightMiddle(box(nodes, key));
    expect(ends(family('family:0.0'))).toEqual([leftMiddle(stack[0]), child('down:0.0.0'), child('down:0.0.1')].sort());
    expect(ends(family('family:0.1'))).toEqual([leftMiddle(stack[1]), leftMiddle(stack[2]), child('down:0.1.0')].sort());
    expect(ends(family('family:0.2'))).toEqual([leftMiddle(stack[3]), child('down:0.2.0')].sort());
    // Every family's upright stands in the middle of the gap, one family under another.
    const uprights = ['family:0.0', 'family:0.1', 'family:0.2'].map((key) => walk(family(key).path).stretches.find((s) => s.upright)!);
    expect(uprights.map((u) => u.at)).toEqual([rootBox.x - 24, rootBox.x - 24, rootBox.x - 24]);
    expect(uprights[1].from).toBeGreaterThan(uprights[0].to);
    expect(uprights[2].from).toBeGreaterThan(uprights[1].to);

    expect(a.name).toBe('Child of p1: a');
    expect(box(nodes, 'partner:0.0.0').name).toBe('Spouse of p1: W1');
    expect(box(nodes, 'down:0.0.1').toggles).toMatchObject([{ direction: 'down', open: false, x: -38, y: boxHeight / 2 - 14, width: 28, height: 28 }]);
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

  it('draws parents and families that rest on a possible match by a line of their own', () => {
    const possible = (number: number) => ({ ...slot(number), throughMatch: throughMatch('q') });
    const one = layoutTree(new Map([[1, slot(1)], [2, slot(2)], [3, possible(3)]]), lone, true);
    const [root, father, mother] = ['root', 'up:2', 'up:3'].map((key) => box(one.nodes, key));
    expect(ends(linkOf(one.links, 'up:1'))).toEqual([rightMiddle(root), leftMiddle(father)].sort());
    expect(linkOf(one.links, 'up:1').possible).toBeFalsy();
    expect(ends(linkOf(one.links, 'through:1'))).toEqual([leftMiddle(mother)]);
    expect(walk(linkOf(one.links, 'through:1').path).points[0]).toEqual({ x: spineOf(linkOf(one.links, 'up:1')), y: middle(root) });
    expect(linkOf(one.links, 'through:1').possible).toBe(true);

    const both = layoutTree(new Map([[1, slot(1)], [2, possible(2)], [3, possible(3)]]), lone, true);
    expect(linkOf(both.links, 'up:1')).toBeUndefined();
    expect(ends(linkOf(both.links, 'through:1'))).toEqual(
      [rightMiddle(box(both.nodes, 'root')), leftMiddle(box(both.nodes, 'up:2')), leftMiddle(box(both.nodes, 'up:3'))].sort(),
    );

    // The line to an empty slot's button starts at the fork of the possible parent's line.
    const alone = layoutTree(new Map([[1, slot(1)], [2, possible(2)]]), lone, true);
    expect(ends(linkOf(alone.links, 'add:3'))).toEqual([leftMiddle(alone.nodes.find((n) => n.key === 'add:3')!)]);

    const own = { ...spouseCouple, coParents: [partner('w')], children: [descendant('a')] };
    const families = layoutTree(slots(1), descendant('p1', [own, { ...own, throughMatch: throughMatch('q') }, { ...own, children: [], closed: true, throughMatch: throughMatch('q') }]), false);
    expect(families.links.map((l) => [l.key, !!l.possible])).toEqual([['family:0.0', false], ['family:0.1', true], ['closed:0.2', true]]);
    // A couple with no children has no line, so the partner says it: each one of a possible family does.
    const childless = { ...spouseCouple, coParents: [partner('w')], children: [] };
    const couples = layoutTree(slots(1), descendant('p1', [childless, { ...childless, throughMatch: throughMatch('q') }]), false);
    expect(couples.links).toEqual([]);
    expect(['partner:0.0.0', 'partner:0.1.0'].map((key) => !!box(couples.nodes, key).possible)).toEqual([false, true]);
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

    // With several families, each one's children are centred on its own boxes.
    const twice = descendant('p1', [
      { ...spouseCouple, coParents: [partner('w1')], children: [descendant('a')] },
      { ...spouseCouple, coParents: [partner('w2')], children: [] },
      { ...spouseCouple, coParents: [partner('w3')], children: [descendant('c')] },
    ]);
    const spread = layoutTree(slots(1), twice, true).nodes;
    const middleOf = (key: string) => middle(box(spread, key));
    expect(middleOf('down:0.0.0')).toBe(middleOf('partner:0.0.0'));
    expect(middleOf('down:0.2.0')).toBe(middleOf('partner:0.2.0'));
  });

  it('draws two children level with their parents', () => {
    const root = descendant('p1', [{ ...spouseCouple, coParents: [partner('w')], children: [descendant('a'), descendant('b', [], true)] }]);
    for (const sizes of [wideSizes, narrowSizes]) {
      const { nodes, links } = layoutTree(slots(1), root, false, new Map(), sizes);
      expect(middle(box(nodes, 'down:0.0.0'))).toBe(middle(box(nodes, 'root')));
      expect(middle(box(nodes, 'down:0.0.1'))).toBe(middle(box(nodes, 'partner:0.0.0')));
      // Lines join parents and children alone.
      expect(links.map((l) => l.key)).toEqual(['toggle:down:0.0.1:down', 'family:0.0']);
    }
  });

  it('puts one band behind a person and all their partners', () => {
    const family = (id: string, ...children: ReturnType<typeof descendant>[]) => ({ ...spouseCouple, coParents: [partner(id)], children });
    const several = layoutTree(slots(1), descendant('p1', [family('w1', descendant('a'), descendant('b')), family('w2')]), false);
    const [root, first, second] = ['root', 'partner:0.0.0', 'partner:0.1.0'].map((key) => box(several.nodes, key));
    expect([first.width, second.width]).toEqual([root.width, root.width]);
    expect(several.bands).toEqual([
      { key: 'band:0', x: root.x - 6, y: root.y - 6, width: root.width + 12, height: second.y + second.height - root.y + 12 },
    ]);
    expect(inBand(several.nodes, several.bands[0])).toEqual(['partner:0.0.0', 'partner:0.1.0', 'root']);

    // Everyone with a partner has one, whether or not they have children, and nobody else.
    const married = descendant('p1', [family('w', descendant('a', [family('x')]), descendant('b', [{ kind: 'unrecorded', coParents: [], children: [descendant('c')] }]), descendant('d'))]);
    const { nodes, bands } = layoutTree(slots(1), married, false);
    expect(bands.map((band) => inBand(nodes, band)).sort()).toEqual([
      ['down:0.0.0', 'partner:0.0.0.0.0'],
      ['down:0.0.1', 'unrecorded:0.0.1.0'],
      ['partner:0.0.0', 'root'],
    ]);
    expect(layoutTree(slots(1), lone, false).bands).toEqual([]);
  });

  it('puts a band behind a father and mother, but not one parent alone', () => {
    const drawn = slots(1, 2, 3, 4, 6, 7);
    drawn.set(3, { ...slot(3), siblings: 1 });
    // The button to add the father's mother and the mother's siblings stand outside.
    const { nodes, bands } = layoutTree(drawn, lone, true, new Map([['p3', [partner('s')]]]));
    expect(bands.map((band) => [band.key, inBand(nodes, band)])).toEqual([
      ['band:up:1', ['up:2', 'up:3']],
      ['band:up:3', ['up:6', 'up:7']],
    ]);
  });

  it('keeps boxes, lines and toggles clear of each other in trees of every shape', () => {
    // A small generator with a fixed seed, so a failure can be run again.
    let seed = 20261224;
    const random = () => {
      seed = (seed * 1103515245 + 12345) % 2147483648;
      return seed / 2147483648;
    };
    const upTo = (n: number) => Math.floor(random() * (n + 1));
    let people = 0;
    const grow = (depth: number): ReturnType<typeof descendant> => {
      const families = Array.from({ length: random() < 0.4 ? 0 : 1 + (random() < 0.3 ? upTo(3) : 0) }, () => {
        const coParents = Array.from({ length: random() < 0.2 ? 0 : random() < 0.1 ? 2 : 1 }, () => partner(`w${people++}`));
        const children = Array.from({ length: depth === 0 ? 0 : upTo(4) }, () => grow(depth - 1));
        return { ...spouseCouple, coParents, children };
      });
      const several = families.length > 1;
      return descendant(
        `d${people++}`,
        families.map((f) => (several && random() < 0.2 ? { ...f, children: [], closed: true } : f)),
        families.length === 0 ? random() < 0.3 : families.some((f) => f.children.length > 0),
      );
    };
    for (let tree = 0; tree < 60; tree++) {
      const sizes = tree % 2 === 0 ? wideSizes : narrowSizes;
      const { nodes, links, bands } = layoutTree(slots(1), grow(4), false, new Map(), sizes);
      const found: string[] = [...crossings(links)];
      // A band holds a person and their partners and no one else, and stands apart from the next.
      for (const band of bands) {
        const path = band.key.slice('band:'.length);
        // A partner's key starts with the person's path, as do those of partners further down, in other columns.
        const own = nodes.filter((n) => n.x === band.x + 6 && (n.key === (path === '0' ? 'root' : `down:${path}`) || new RegExp(`^(partner|unrecorded):${path}\\.`).test(n.key)));
        if (own.length < 2 || inBand(nodes, band).join() !== own.map((n) => n.key).sort().join()) {
          found.push(`${band.key} holds ${inBand(nodes, band).join(', ')}`);
        }
      }
      for (const column of grouped(bands, (band) => band.x)) {
        column.sort((a, b) => a.y - b.y);
        column.slice(1).forEach((band, i) => {
          if (band.y - (column[i].y + column[i].height) < 8) {
            found.push(`${band.key} is too close to ${column[i].key}`);
          }
        });
      }
      for (const column of grouped(nodes, (n) => n.x)) {
        column.sort((a, b) => a.y - b.y);
        column.slice(1).forEach((n, i) => {
          if (n.y - (column[i].y + column[i].height) < rowGap) {
            found.push(`${n.key} is too close to ${column[i].key}`);
          }
        });
      }
      const uprights = stretchesOf(links).filter((s) => s.upright);
      for (const same of grouped(uprights, (u) => u.at)) {
        same.sort((a, b) => a.from - b.from);
        same.slice(1).forEach((u, i) => {
          if (u.from - same[i].to < rowGap) {
            found.push(`${u.key} runs into ${same[i].key}`);
          }
        });
      }
      // The runs that meet an upright are level or at least half a row apart.
      for (const link of links.filter((l) => l.key.startsWith('family:'))) {
        const ys = walk(link.path).stretches.filter((s) => !s.upright).map((s) => s.at).sort((a, b) => a - b);
        ys.slice(1).forEach((y, i) => {
          if (y !== ys[i] && y - ys[i] < (sizes.boxHeight + rowGap) / 2) {
            found.push(`${link.key} has a kink of ${y - ys[i]}`);
          }
        });
      }
      // A toggle stands clear of every upright but its own line's, and of the next toggle.
      const toggles = nodes.flatMap((n) => n.toggles.map((t) => ({ key: n.key, x: n.x + t.x + 14, y: n.y + t.y + 14 })));
      for (const t of toggles) {
        const on = uprights.filter((u) => u.at === t.x && u.from <= t.y + 14 && u.to >= t.y - 14);
        const near = toggles.filter((o) => o.x === t.x && Math.abs(o.y - t.y) < 28);
        if (on.length > 1 || near.length > 1) {
          found.push(`the toggle of ${t.key} is on ${[...on, ...near].map((o) => o.key).join(', ')}`);
        }
      }
      expect(found, `tree ${tree}`).toEqual([]);
    }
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
    const stretches = stretchesOf(links);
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

  it("stands a person's families one under another so that no family's line crosses another's", () => {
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
    expect(root.toggles.map((t) => `${t.direction}:${t.x},${t.y}`)).toEqual([`up:266,${boxHeight / 2 - 14}`, `down:-38,${boxHeight / 2 - 14}`]);
  });

  it('stands an open toggle downward midway between the parents, on the line from them to the children', () => {
    const family = { ...spouseCouple, coParents: [partner('w')], children: [descendant('c')] };
    const { nodes, links } = layoutTree(slots(1), descendant('p1', [family], true), false);
    const root = box(nodes, 'root');
    const toggle = root.toggles.find((t) => t.direction === 'down')!;
    expect(root.y + toggle.y + toggle.height / 2).toBe((middle(root) + middle(box(nodes, 'partner:0.0.0'))) / 2);
    expect(root.x + toggle.x + toggle.width / 2).toBe(spineOf(linkOf(links, 'family:0.0')));
    expect(links.some((l) => l.key === 'toggle:root:down')).toBe(false);
  });

  describe('the toggles of someone with several families', () => {
    const children = (id: string, count: number) => Array.from({ length: count }, (_, i) => descendant(`${id}${i}`));
    /** Families with these many children each, a negative count for a closed one. */
    const several = (...counts: number[]) =>
      descendant('p1', counts.map((count, f) => ({ ...spouseCouple, coParents: [partner(`w${f}`)], children: children(`c${f}_`, Math.max(count, 0)), closed: count < 0 })), true);
    const partnerBox = (nodes: TreeNode[], f: number) => box(nodes, `partner:0.${f}.0`);

    it("stand one on each family's line, level with the other parent's box, and none by the person's", () => {
      const { nodes } = layoutTree(slots(1), several(2, 0, -1), false);
      expect(box(nodes, 'root').toggles.filter((t) => t.direction === 'down')).toEqual([]);
      expect(partnerBox(nodes, 0).toggles).toEqual([
        { direction: 'down', person: descendant('p1').person, family: { key: 'p1.w0', coParents: [partner('w0')] }, open: true, x: -38, y: boxHeight / 2 - 14, width: 28, height: 28 },
      ]);
      // One with no children has nothing to show or hide.
      expect(partnerBox(nodes, 1).toggles).toEqual([]);
      expect(partnerBox(nodes, 2).toggles).toMatchObject([{ open: false, family: { key: 'p1.w2' } }]);

      const unrecorded = { kind: 'unrecorded' as const, coParents: [], children: children('u', 1) };
      const mixed = layoutTree(slots(1), descendant('p1', [...several(1).families, unrecorded], true), false).nodes;
      expect(mixed.find((n) => n.key === 'unrecorded:0.1')!.toggles).toMatchObject([{ open: true, family: { key: 'p1', coParents: [] } }]);
    });

    it("keep clear of every other family's line", () => {
      for (const counts of [[3, 1], [1, 3], [1, 0], [0, 2], [2, 2, 2], [4, 1, 1, 4], [-1, 3], [3, -1, 2]]) {
        const { nodes, links } = layoutTree(slots(1), several(...counts), false);
        expect(crossings(links), counts.join(',')).toEqual([]);
        counts.forEach((_, f) => {
          const other = partnerBox(nodes, f);
          for (const t of other.toggles) {
            const [left, top] = [other.x + t.x, other.y + t.y];
            const own = [`family:0.${f}`, `closed:0.${f}`];
            // On its own line, which runs level from the other parent's box through its middle.
            expect(links.filter((l) => own.includes(l.key)).flatMap((l) => walk(l.path).stretches).some((st) => !st.upright && st.at === top + 14 && st.from <= left + 14 && st.to === other.x)).toBe(true);
            for (const link of links) {
              for (const { upright, at, from, to } of walk(link.path).stretches) {
                if (own.includes(link.key)) {
                  continue;
                }
                const [across, along] = upright ? [left, top] : [top, left];
                const under = at >= across && at <= across + 28 && from <= along + 28 && to >= along;
                expect(under, `${link.key} of ${counts.join(',')}`).toBe(false);
              }
            }
          }
        });
      }
    });

    it('draw a closed family as a short line, joining its other parents when it has more', () => {
      const pair = { kind: 'coParents' as const, coParents: [partner('x'), partner('y')], children: [], closed: true };
      const { nodes, links } = layoutTree(slots(1), descendant('p1', [...several(-2).families, pair], true), false);
      const [w, x, y] = ['partner:0.0.0', 'partner:0.1.0', 'partner:0.1.1'].map((key) => box(nodes, key));
      expect(linkOf(links, 'closed:0.0').path).toBe(`M${w.x},${middle(w)}H${w.x - 24}`);
      expect(ends(linkOf(links, 'closed:0.1'))).toEqual([leftMiddle(x), leftMiddle(y)].sort());
      expect([x.toggles.length, y.toggles.length]).toEqual([1, 0]);
      expect(x.y + x.toggles[0].y + 14).toBe((middle(x) + middle(y)) / 2);
      expect(links.some((l) => l.key.startsWith('family:'))).toBe(false);
    });
  });

  describe('sibling rows', () => {
    const withSiblings = (...counts: [number, number][]) => {
      const drawn = slots(1, 2, 3, 4, 5, 6, 7);
      for (const [number, count] of counts) {
        drawn.set(number, { ...slot(number), siblings: count });
      }
      return drawn;
    };
    const rows = (...ids: string[]) => ids.map((id) => partner(id));

    it("stand over a father, the oldest on top, and join the father's line", () => {
      const { nodes, links } = layoutTree(withSiblings([2, 3]), lone, false, new Map([['p2', rows('a', 'b', 'c')]]));
      const father = box(nodes, 'up:2');
      const [a, b, c] = ['a', 'b', 'c'].map((id) => box(nodes, `sibling:2:${id}`));
      for (const row of [a, b, c]) {
        expect(row.side).toBe('sibling');
        expect(row.x).toBe(father.x);
        expect(row.width).toBe(father.width);
        expect(row.height).toBe(rowHeight);
        expect(row.toggles).toEqual([]);
      }
      // The toggle for them stands between the box and the rows.
      expect(c.y + c.height).toBe(father.y - siblingsGap - rowHeight - 8);
      expect(b.y + b.height).toBe(c.y - 8);
      expect(a.y + a.height).toBe(b.y - 8);
      expect(a.name).toBe('Sibling of P2: a');
      // One line joins the rows, each by a run from its right edge to an upright of their own, which ends at the
      // father's line to his parents.
      const { stretches, points } = walk(linkOf(links, 'siblings:2').path);
      const upright = stretches.filter((st) => st.upright);
      expect(upright.length).toBe(1);
      expect(upright[0].at).toBe(father.x + father.width + 8);
      for (const row of [a, b, c]) {
        expect(points).toContainEqual({ x: row.x + row.width, y: middle(row) });
      }
      expect([upright[0].from, upright[0].to]).toEqual([middle(a), middle(father)]);
      const toParents = walk(linkOf(links, 'up:2').path).stretches.filter((st) => !st.upright && st.at === middle(father));
      expect(toParents).toEqual([{ upright: false, at: middle(father), from: father.x + father.width, to: father.x + father.width + 24 }]);
    });

    it('stand under a mother, the oldest on top, so that nothing comes between her and the father', () => {
      const drawn = slots(1, 2, 3, 6);
      drawn.set(3, { ...slot(3), siblings: 2 });
      const { nodes, links } = layoutTree(drawn, lone, false, new Map([['p3', rows('a', 'b')]]));
      const father = box(nodes, 'up:2');
      const mother = box(nodes, 'up:3');
      const [a, b] = ['a', 'b'].map((id) => box(nodes, `sibling:3:${id}`));
      expect(mother.y).toBe(father.y + boxHeight + rowGap);
      expect(mother.toggles.find((t) => t.direction === 'siblings')).toMatchObject({ direction: 'siblings', open: true, count: 2, x: 0, y: boxHeight + siblingsGap, width: 256, height: rowHeight });
      expect(a.y).toBe(mother.y + boxHeight + siblingsGap + rowHeight + 8);
      expect(b.y).toBe(a.y + rowHeight + 8);
      const upright = walk(linkOf(links, 'siblings:3').path).stretches.filter((st) => st.upright);
      expect(upright.map((st) => [st.from, st.to])).toEqual([[middle(mother), middle(b)]]);
      // They change nothing between the two.
      const closed = layoutTree(drawn, lone, false).nodes;
      expect(box(closed, 'up:3').y - box(closed, 'up:2').y).toBe(mother.y - father.y);
    });

    it("never run into another person's lines, however far they reach past the person's parents", () => {
      // Between the two couples the grandmother's rows come down and the grandfather's go up, and the parents' own reach
      // out past where their lines fork.
      const drawn = slots(1, 2, 3, 4, 5, 6, 7, 8, 11, 12, 15);
      for (const n of [2, 3, 5, 6]) {
        drawn.set(n, { ...slot(n), siblings: 4 });
      }
      const open = new Map([2, 3, 5, 6].map((n) => [`p${n}`, rows('a', 'b', 'c', 'd')]));
      const { links } = layoutTree(drawn, lone, false, open);
      expect(links.filter((l) => l.key.startsWith('siblings:')).length).toBe(4);
      const uprights = stretchesOf(links).filter((st) => st.upright);
      for (const [i, one] of uprights.entries()) {
        for (const other of uprights.slice(i + 1)) {
          const meet = one.at === other.at && one.from < other.to && other.from < one.to;
          expect(meet, `${one.key} and ${other.key}`).toBe(false);
        }
      }
    });

    it('push the neighbours in their generation away, so no box or row overlaps another', () => {
      const many = ['a', 'b', 'c', 'd', 'e', 'f', 'g', 'h'];
      const drawn = slots(1, 2, 3, 4, 5, 6, 7, 11, 12);
      for (const n of [2, 3, 5, 6]) {
        drawn.set(n, { ...slot(n), siblings: 8 });
      }
      const siblings = new Map([2, 3, 5, 6].map((n) => [`p${n}`, rows(...many)]));
      const { nodes } = layoutTree(drawn, lone, false, siblings);
      expect(nodes.filter((n) => n.kind === 'person' && n.side === 'sibling').length).toBe(32);
      for (const [i, one] of nodes.entries()) {
        for (const other of nodes.slice(i + 1)) {
          expect(overlaps(one, other), `${one.key} and ${other.key}`).toBe(false);
        }
      }
      // Where one couple's mother has them under her and the next couple's father over him, the last row and the first
      // keep the gap between cousins' boxes.
      expect(box(nodes, 'sibling:6:a').y - (box(nodes, 'sibling:5:h').y + rowHeight)).toBe(2 * rowGap);
      // The couples themselves stand as close as ever.
      expect(box(nodes, 'up:5').y - (box(nodes, 'up:4').y + boxHeight)).toBe(rowGap);
      expect(box(nodes, 'up:7').y - (box(nodes, 'up:6').y + boxHeight)).toBe(rowGap);
    });

    it("stand over the root, clear of the root's partners", () => {
      const married = descendant('p1', [{ ...spouseCouple, coParents: [partner('w')], children: [] }]);
      const drawn = slots(1, 2, 3);
      drawn.set(1, { ...slot(1), siblings: 2 });
      const { nodes } = layoutTree(drawn, married, false, new Map([['p1', rows('a', 'b')]]));
      const root = box(nodes, 'root');
      expect(box(nodes, 'sibling:1:b').y + rowHeight).toBe(root.y - siblingsGap - rowHeight - 8);
      expect(box(nodes, 'sibling:1:a').y).toBeLessThan(box(nodes, 'sibling:1:b').y);
      expect(box(nodes, 'partner:0.0.0').y).toBe(root.y + boxHeight + rowGap);
    });

    it('have a toggle next to the box, as wide as it, with their number, for whoever offers them', () => {
      const drawn = withSiblings([2, 3], [4, 5]);
      const closed = layoutTree(drawn, lone, false).nodes;
      const toggles = (nodes: TreeNode[], key: string) => box(nodes, key).toggles;
      expect(toggles(closed, 'up:2')).toMatchObject([
        { direction: 'up', open: true, x: 256 + 24 - 14, y: boxHeight / 2 - 14, width: 28, height: 28 },
        { direction: 'siblings', open: false, count: 3, x: 0, y: -siblingsGap - rowHeight, width: 256, height: rowHeight },
      ]);
      // No siblings, or no parent drawn to hang them from: none, and no rows even when some are passed.
      expect(toggles(closed, 'up:3').map((t) => t.direction)).toEqual(['up']);
      expect(toggles(closed, 'up:4')).toEqual([]);
      const open = layoutTree(drawn, lone, false, new Map([['p2', rows('a')], ['p4', rows('z')]])).nodes;
      expect(toggles(open, 'up:2')[1].open).toBe(true);
      expect(open.some((n) => n.key.startsWith('sibling:4:'))).toBe(false);
    });

    it('are read after the person they stand by', () => {
      const drawn = withSiblings([1, 1], [2, 2]);
      const { nodes } = layoutTree(drawn, lone, false, new Map([['p1', rows('r')], ['p2', rows('a', 'b')]]));
      expect(nodes.map((n) => n.key)).toEqual(['root', 'sibling:1:r', 'up:2', 'sibling:2:a', 'sibling:2:b', 'up:3', 'up:4', 'up:5', 'up:6', 'up:7']);
    });
  });

  it("leaves room for the root's siblings toggle at the top of the chart", () => {
    const { nodes } = layoutTree(new Map([[1, { ...slot(1), siblings: 1 }], [2, slot(2)]]), lone, false);
    const root = box(nodes, 'root');
    const toggle = root.toggles.find((t) => t.direction === 'siblings')!;
    expect(root.y + toggle.y).toBe(32);
  });

  it('places narrower boxes on a phone, as far apart as the wide ones', () => {
    const drawn = slots(1, 2, 3);
    drawn.set(1, { ...slot(1), siblings: 2 });
    const root = descendant('p1', [{ ...spouseCouple, coParents: [partner('w')], children: [descendant('a'), descendant('b')] }], true);
    const rows = new Map([['p1', [partner('x'), partner('y')]]]);
    const { nodes, links } = layoutTree(drawn, root, true, rows, narrowSizes);
    const people = nodes.filter((n) => n.kind === 'person');
    expect(new Set(people.map((n) => n.width))).toEqual(new Set([narrowSizes.boxWidth]));
    const rootBox = box(nodes, 'root');
    expect(box(nodes, 'up:2').x - (rootBox.x + rootBox.width)).toBe(48);
    expect(rootBox.x - (box(nodes, 'down:0.0.0').x + narrowSizes.boxWidth)).toBe(48);
    expect(box(nodes, 'sibling:1:x').height).toBe(narrowSizes.rowHeight);
    expect(nodes.filter((n) => n.kind === 'add').map((n) => [n.width, n.height])).toEqual([[narrowSizes.boxWidth, narrowSizes.rowHeight], [narrowSizes.boxWidth, narrowSizes.rowHeight]]);
    expect(rootBox.toggles.find((t) => t.direction === 'siblings')).toMatchObject({ x: 0, width: narrowSizes.boxWidth, height: narrowSizes.rowHeight });
    expect(ends(linkOf(links, 'up:1'))).toEqual([rightMiddle(rootBox), leftMiddle(box(nodes, 'up:2')), leftMiddle(box(nodes, 'up:3'))].sort());
    for (const [i, one] of nodes.entries()) {
      for (const other of nodes.slice(i + 1)) {
        expect(overlaps(one, other), `${one.key} and ${other.key}`).toBe(false);
      }
    }
  });

  it('lists nodes as the page reads them: root, ancestors by slot, then descendants depth first', () => {
    const root = descendant('p1', [{ kind: 'unrecorded', coParents: [], children: [descendant('a')] }]);
    const { nodes } = layoutTree(slots(1, 3, 2), root, true);
    expect(nodes.map((n) => n.key)).toEqual(['root', 'up:2', 'up:3', 'add:4', 'add:6', 'unrecorded:0.0', 'down:0.0.0']);
  });
});
