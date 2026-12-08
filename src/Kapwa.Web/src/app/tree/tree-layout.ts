import { hierarchy, tree } from 'd3-hierarchy';
import { DescendantView, DescentFamilyView, PedigreeSlotView, TreePersonView } from '../core/models';
import { canExpandUp } from './tree-data';
import { AddAction, addActionsFor, ancestorName, descendantName } from './tree-lines';

/** The sizes the layout places in, in CSS pixels before zoom. */
export const boxWidth = 256;
export const boxHeight = 88;
export const addHeight = 40;
export const familyWidth = 176;
export const familyHeight = 32;
const rowGap = 16;
const columnGap = 48;
const padding = 32;

/** How far apart two generations of ancestors sit, and two generations of descendants with a family between them. */
const ancestorPitch = boxWidth + columnGap;
const descendantPitch = boxWidth + familyWidth + 2 * columnGap;

/** A toggle that shows or hides more of the tree beside a box. */
export interface Toggle {
  direction: 'up' | 'down';
  open: boolean;
}

interface Placed {
  key: string;
  /** The left and top of the node, from the top left of the chart. */
  x: number;
  y: number;
  width: number;
  height: number;
}

/** A person's box. `slot` is set for the root and ancestors, `parent` for descendants. */
export interface PersonNode extends Placed {
  kind: 'person';
  side: 'root' | 'up' | 'down';
  person: TreePersonView;
  slot?: PedigreeSlotView;
  /** The box's accessible name. */
  name: string;
  moreParents: number;
  toggles: Toggle[];
}

export interface AddNode extends Placed {
  kind: 'add';
  action: AddAction;
}

/** The co-parent or parents a descendant's children share, between the descendant and the children. */
export interface FamilyNode extends Placed {
  kind: 'family';
  family: DescentFamilyView;
}

export type TreeNode = PersonNode | AddNode | FamilyNode;

export interface TreeLayout {
  /** Every node in reading order: the root, the ancestors by slot, then the descendants depth first. */
  nodes: TreeNode[];
  /** The connectors, as SVG path data. */
  links: { key: string; path: string }[];
  width: number;
  height: number;
  /** The root box, to centre the view on. */
  root: PersonNode;
}

type UpDatum = { kind: 'person'; slot: PedigreeSlotView } | { kind: 'add'; action: AddAction };
type DownDatum =
  | { kind: 'person'; node: DescendantView; parent: TreePersonView | null; path: string }
  | { kind: 'family'; family: DescentFamilyView; parent: TreePersonView; path: string };

/** A link from the right middle of one node to the left middle of another, bending halfway across the gap. */
function elbow(fromX: number, fromY: number, toX: number, toY: number): string {
  const middle = (fromX + toX) / 2;
  return `M${fromX},${fromY}H${middle}V${toY}H${toX}`;
}

/**
 * Places the root's ancestors to its right, each father above his child's mother, and its descendants to its left,
 * each person's families in a narrow column between them and their children. Both sides are laid out as tidy trees,
 * so a branch opened deep on one side does not spread the rest of the tree apart.
 */
export function layoutTree(slots: ReadonlyMap<number, PedigreeSlotView>, descendants: DescendantView): TreeLayout {
  const rootSlot = slots.get(1);
  if (!rootSlot) {
    throw new Error('The ancestors must hold the root in slot 1.');
  }

  // Ancestors: each person's children in the hierarchy are their father, then their mother, or the actions that add them.
  const upChildren = (datum: UpDatum): UpDatum[] => {
    if (datum.kind === 'add') {
      return [];
    }
    const n = datum.slot.number;
    const result: UpDatum[] = [];
    const adds = addActionsFor(datum.slot, slots);
    for (const parent of [n * 2, n * 2 + 1]) {
      const slot = slots.get(parent);
      const add = adds.find((a) => a.first === parent);
      if (slot) {
        result.push({ kind: 'person', slot });
      } else if (add) {
        result.push({ kind: 'add', action: add });
      }
    }
    return result;
  };
  const up = tree<UpDatum>()
    .nodeSize([boxHeight + rowGap, ancestorPitch])
    .separation((a, b) => (a.parent === b.parent ? 1 : 1.25))(hierarchy<UpDatum>({ kind: 'person', slot: rootSlot }, upChildren));

  // Descendants: person, then each of their families, then the family's children.
  const downChildren = (datum: DownDatum): DownDatum[] =>
    datum.kind === 'person'
      ? datum.node.families.map((family, i) => ({ kind: 'family', family, parent: datum.node.person, path: `${datum.path}.${i}` }))
      : datum.family.children.map((node, i) => ({ kind: 'person', node, parent: datum.parent, path: `${datum.path}.${i}` }));
  const down = tree<DownDatum>()
    .nodeSize([boxHeight + rowGap, 1])
    .separation((a, b) => (a.parent === b.parent ? 1 : 1.25))(
      hierarchy<DownDatum>({ kind: 'person', node: descendants, parent: null, path: '0' }, downChildren),
    );

  const nodes: TreeNode[] = [];
  const links: { key: string; path: string }[] = [];
  const centreY = (node: { x: number }) => node.x;

  // The root, shared by both sides.
  const root: PersonNode = {
    kind: 'person',
    side: 'root',
    key: 'root',
    person: rootSlot,
    slot: rootSlot,
    name: ancestorName(rootSlot, undefined),
    moreParents: rootSlot.moreParents,
    toggles: upToggles(rootSlot, slots).concat(downToggles(descendants)),
    x: -boxWidth / 2,
    y: -boxHeight / 2,
    width: boxWidth,
    height: boxHeight,
  };
  nodes.push(root);

  const ancestors: TreeNode[] = [];
  for (const node of up.descendants()) {
    if (node.depth === 0) {
      continue;
    }
    const datum = node.data;
    const left = node.depth * ancestorPitch - boxWidth / 2;
    const childNode = node.parent!;
    const childRight = (childNode.depth === 0 ? 0 : childNode.depth * ancestorPitch) + boxWidth / 2;
    if (datum.kind === 'person') {
      const child = childNode.data.kind === 'person' ? childNode.data.slot : undefined;
      ancestors.push({
        kind: 'person',
        side: 'up',
        key: `up:${datum.slot.number}`,
        person: datum.slot,
        slot: datum.slot,
        name: ancestorName(datum.slot, child),
        moreParents: datum.slot.moreParents,
        toggles: upToggles(datum.slot, slots),
        x: left,
        y: centreY(node) - boxHeight / 2,
        width: boxWidth,
        height: boxHeight,
      });
      links.push({ key: `up:${datum.slot.number}`, path: elbow(childRight, centreY(childNode), left, centreY(node)) });
    } else {
      ancestors.push({
        kind: 'add',
        key: `add:${datum.action.slot}`,
        action: datum.action,
        x: left,
        y: centreY(node) - addHeight / 2,
        width: boxWidth,
        height: addHeight,
      });
    }
  }
  const slotOf = (node: TreeNode) => (node.kind === 'person' ? node.slot!.number : node.kind === 'add' ? node.action.first : 0);
  nodes.push(...ancestors.sort((a, b) => slotOf(a) - slotOf(b)));

  // Descendants, depth first. A person k generations down sits k pitches left of the root; their families sit in the
  // gap to their left.
  const personLeft = (generation: number) => -generation * descendantPitch - boxWidth / 2;
  const familyLeft = (generation: number) => personLeft(generation) - columnGap - familyWidth;
  down.eachBefore((node) => {
    if (node.depth === 0) {
      return;
    }
    const datum = node.data;
    if (datum.kind === 'family') {
      const generation = (node.depth - 1) / 2;
      const left = familyLeft(generation);
      nodes.push({
        kind: 'family',
        key: `family:${datum.path}`,
        family: datum.family,
        x: left,
        y: centreY(node) - familyHeight / 2,
        width: familyWidth,
        height: familyHeight,
      });
      links.push({ key: `family:${datum.path}`, path: elbow(left + familyWidth, centreY(node), personLeft(generation), centreY(node.parent!)) });
      return;
    }
    const generation = node.depth / 2;
    const left = personLeft(generation);
    const parent = datum.parent!;
    nodes.push({
      kind: 'person',
      side: 'down',
      key: `down:${datum.path}`,
      person: datum.node.person,
      name: descendantName(datum.node.person, parent),
      moreParents: 0,
      toggles: downToggles(datum.node),
      x: left,
      y: centreY(node) - boxHeight / 2,
      width: boxWidth,
      height: boxHeight,
    });
    const family = node.parent!;
    links.push({ key: `down:${datum.path}`, path: elbow(left + boxWidth, centreY(node), familyLeft(generation - 1), centreY(family)) });
  });

  // Move everything so the chart starts at the padding.
  const minX = Math.min(...nodes.map((n) => n.x)) - padding;
  const minY = Math.min(...nodes.map((n) => n.y)) - padding;
  const maxX = Math.max(...nodes.map((n) => n.x + n.width)) + padding;
  const maxY = Math.max(...nodes.map((n) => n.y + n.height)) + padding;
  for (const node of nodes) {
    node.x -= minX;
    node.y -= minY;
  }
  return {
    nodes,
    links: links.map((l) => ({ key: l.key, path: shift(l.path, -minX, -minY) })),
    width: maxX - minX,
    height: maxY - minY,
    root,
  };
}

/** The toggle beside an ancestor or the root that shows more ancestors: open once their parents are drawn. */
function upToggles(slot: PedigreeSlotView, slots: ReadonlyMap<number, PedigreeSlotView>): Toggle[] {
  if (!canExpandUp(slot)) {
    return [];
  }
  return [{ direction: 'up', open: slots.has(slot.number * 2) || slots.has(slot.number * 2 + 1) }];
}

/** The toggle beside a descendant or the root that shows their children: open once their families are drawn. */
function downToggles(node: DescendantView): Toggle[] {
  return node.childrenBeyond ? [{ direction: 'down', open: node.families.length > 0 }] : [];
}

/** Moves every absolute coordinate in path data made by `elbow`. */
function shift(path: string, dx: number, dy: number): string {
  return path.replace(/([MHV])(-?[\d.]+)(?:,(-?[\d.]+))?/g, (_, command: string, a: string, b?: string) => {
    if (command === 'M') {
      return `M${Number(a) + dx},${Number(b) + dy}`;
    }
    return command === 'H' ? `H${Number(a) + dx}` : `V${Number(a) + dy}`;
  });
}
