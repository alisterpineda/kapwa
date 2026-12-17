import { PedigreeSlotView } from '../core/models';
import { descendant } from '../testing/tree';
import { PersonNode, TreeNode, addHeight, addWidth, layoutTree } from './tree-layout';

function slot(number: number, sex = number % 2 === 0 ? 'male' : 'female', parentsBeyond = false): PedigreeSlotView {
  return { number, personId: `p${number}`, sex, moreParents: 0, untrusted: { nameAsWritten: `P${number}` }, parentsBeyond };
}


function slots(...numbers: number[]): Map<number, PedigreeSlotView> {
  return new Map(numbers.map((n) => [n, slot(n)]));
}

const lone = descendant('p1');
const box = (nodes: TreeNode[], key: string) => nodes.find((n) => n.key === key)! as PersonNode;
const middle = (n: TreeNode) => n.y + n.height / 2;

function overlaps(a: TreeNode, b: TreeNode): boolean {
  return a.x < b.x + b.width && b.x < a.x + a.width && a.y < b.y + b.height && b.y < a.y + a.height;
}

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
    expect(box(nodes, 'up:3').toggles).toEqual([{ direction: 'up', open: false }]);
  });

  it('offers no add buttons to someone who cannot edit', () => {
    const { nodes, links } = layoutTree(slots(1, 2), lone, false);
    expect(nodes.some((n) => n.kind === 'add')).toBe(false);
    expect(links.some((l) => l.missing)).toBe(false);
  });

  it("stacks each family's other parent under the person and hangs the children from it", () => {
    const person = (personId: string) => ({ personId, sex: 'female', untrusted: { nameAsWritten: personId.toUpperCase() } });
    const root = descendant('p1', [
      { kind: 'marriage', coParents: [person('w1')], children: [descendant('a'), descendant('b', [], true)] },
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
    const ends = (key: string) => links.filter((l) => l.key === key || l.key.startsWith(`${key}:`)).map((l) => l.path.match(/H(-?[\d.]+)$/)![1] + ',' + l.path.match(/V(-?[\d.]+)H/)![1]);
    const leftMiddle = (n: TreeNode) => `${n.x},${middle(n)}`;
    expect(ends('down:0.0.0')).toEqual([leftMiddle(stack[0])]);
    expect(ends('down:0.0.1')).toEqual([leftMiddle(stack[0])]);
    expect(ends('down:0.1.0')).toEqual([leftMiddle(stack[1]), leftMiddle(stack[2])]);
    expect(ends('down:0.2.0')).toEqual([leftMiddle(stack[3])]);

    expect(a.name).toBe('Child of p1: a');
    expect(box(nodes, 'partner:0.0.0').name).toBe('Spouse of p1: W1');
    expect(box(nodes, 'down:0.0.1').toggles).toEqual([{ direction: 'down', open: false }]);
  });

  it("joins a lone family's children to the person as well as to the other parent", () => {
    const wife = { personId: 'w1', sex: 'female', untrusted: { nameAsWritten: 'W1' } };
    const root = descendant('p1', [
      { kind: 'marriage', coParents: [wife], children: [descendant('a', [{ kind: 'unrecorded', coParents: [], children: [descendant('a1')] }]), descendant('b')] },
    ]);
    const { nodes, links } = layoutTree(slots(1), root, true);
    const ends = (key: string) => links.filter((l) => l.key.startsWith(`${key}:`)).map((l) => l.path.match(/H(-?[\d.]+)$/)![1] + ',' + l.path.match(/V(-?[\d.]+)H/)![1]);
    const leftMiddle = (n: TreeNode) => `${n.x},${middle(n)}`;
    const rootBox = box(nodes, 'root');
    const a = box(nodes, 'down:0.0.0');
    expect(ends('down:0.0.0')).toEqual([leftMiddle(rootBox), leftMiddle(box(nodes, 'partner:0.0.0'))]);
    expect(ends('down:0.0.1')).toEqual([leftMiddle(rootBox), leftMiddle(box(nodes, 'partner:0.0.0'))]);
    expect(ends('down:0.0.0.0.0')).toEqual([leftMiddle(a), leftMiddle(nodes.find((n) => n.key === 'unrecorded:0.0.0.0')!)]);
    expect(links.some((l) => l.key === 'down:0.0.0')).toBe(false);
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
        kind: 'marriage' as const,
        coParents: [{ personId: `${id}w${i}`, sex: 'female', untrusted: { nameAsWritten: `${id}w${i}` } }],
        children: [descendant(`${id}c${i}`)],
      })));
    deepChildren.families.push({ kind: 'unrecorded', coParents: [], children: [many('m3', 3), many('m2', 2)] });
    const { nodes, width, height } = layoutTree(slots(...numbers), deepChildren, true);
    for (let i = 0; i < nodes.length; i++) {
      for (let j = i + 1; j < nodes.length; j++) {
        expect(overlaps(nodes[i], nodes[j]), `${nodes[i].key} and ${nodes[j].key}`).toBe(false);
      }
    }
    expect(nodes.every((n) => n.x >= 0 && n.y >= 0 && n.x + n.width <= width && n.y + n.height <= height)).toBe(true);
  });

  it('lists nodes as the page reads them: root, ancestors by slot, then descendants depth first', () => {
    const root = descendant('p1', [{ kind: 'unrecorded', coParents: [], children: [descendant('a')] }]);
    const { nodes } = layoutTree(slots(1, 3, 2), root, true);
    expect(nodes.map((n) => n.key)).toEqual(['root', 'up:2', 'up:3', 'add:4', 'add:6', 'unrecorded:0.0', 'down:0.0.0']);
  });
});
