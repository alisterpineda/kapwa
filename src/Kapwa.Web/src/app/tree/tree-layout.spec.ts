import { PedigreeSlotView } from '../core/models';
import { descendant } from '../testing/tree';
import { FamilyNode, PersonNode, TreeNode, layoutTree } from './tree-layout';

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
    const { nodes } = layoutTree(slots(1, 2, 3, 4, 5), lone);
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

  it('offers to add parents at every end of line, and not where parents are recorded but not drawn', () => {
    const chart = slots(1, 2, 3);
    chart.set(3, slot(3, 'female', true));
    const { nodes } = layoutTree(chart, lone);
    const adds = nodes.filter((n) => n.kind === 'add').map((n) => (n.kind === 'add' ? n.action.slot : ''));
    expect(adds).toEqual(['4-5']);
    expect(box(nodes, 'up:3').toggles).toEqual([{ direction: 'up', open: false }]);
  });

  it('puts descendants left of the root, with each family between parent and children', () => {
    const root = descendant('p1', [
      { kind: 'marriage', coParents: [{ personId: 'w', sex: 'female', untrusted: { nameAsWritten: 'W' } }], children: [descendant('a'), descendant('b', [], true)] },
      { kind: 'unrecorded', coParents: [], children: [descendant('c')] },
    ]);
    const { nodes } = layoutTree(slots(1), root);
    const rootBox = box(nodes, 'root');
    const family = nodes.find((n) => n.key === 'family:0.0') as FamilyNode;
    const a = box(nodes, 'down:0.0.0');
    expect(family.x + family.width).toBeLessThan(rootBox.x);
    expect(a.x + a.width).toBeLessThan(family.x);
    expect(a.name).toBe('Child of p1: a');
    expect(box(nodes, 'down:0.0.1').toggles).toEqual([{ direction: 'down', open: false }]);
    expect(middle(a)).toBeLessThan(middle(box(nodes, 'down:0.1.0')));
  });

  it('keeps every box apart when one branch is opened far deeper than the rest', () => {
    const numbers = [1, 2, 3, 4, 5, 6, 7];
    for (let n = 8; n < 256; n *= 2) {
      numbers.push(n, n + 1);
    }
    const deepChildren = descendant('p1', [
      { kind: 'unrecorded', coParents: [], children: [descendant('a', [{ kind: 'unrecorded', coParents: [], children: [descendant('a1'), descendant('a2')] }]), descendant('b')] },
    ]);
    const { nodes, width, height } = layoutTree(slots(...numbers), deepChildren);
    for (let i = 0; i < nodes.length; i++) {
      for (let j = i + 1; j < nodes.length; j++) {
        expect(overlaps(nodes[i], nodes[j]), `${nodes[i].key} and ${nodes[j].key}`).toBe(false);
      }
    }
    expect(nodes.every((n) => n.x >= 0 && n.y >= 0 && n.x + n.width <= width && n.y + n.height <= height)).toBe(true);
  });

  it('lists nodes as the page reads them: root, ancestors by slot, then descendants depth first', () => {
    const root = descendant('p1', [{ kind: 'unrecorded', coParents: [], children: [descendant('a')] }]);
    const { nodes } = layoutTree(slots(1, 3, 2), root);
    expect(nodes.map((n) => n.key)).toEqual(['root', 'up:2', 'up:3', 'add:4-5', 'add:6-7', 'family:0.0', 'down:0.0.0']);
  });
});
