import { HierarchyNode, HierarchyPointNode, hierarchy, tree } from 'd3-hierarchy';
import { DescendantView, DescentFamilyView, PedigreeSlotView, TreePersonView } from '../core/models';
import type { Area } from './pan-zoom';
import { Direction, TreeSiblingRows, canExpandUp, offersSiblings } from './tree-data';
import { AddAction, addActionsFor, ancestorName, descendantName, partnerName, partnerRelation, siblingName, siblingRelation } from './tree-lines';

/** The sizes the layout places in, in CSS pixels before zoom. */
export const boxWidth = 256;
export const boxHeight = 80;
/** The button in a missing parent's place, a short one at the start of the column. */
export const addWidth = 144;
export const addHeight = 32;
/** A partner's box, and the dashed box of an other parent not recorded, stacked under a descendant or the root. */
export const partnerHeight = 64;
/** A sibling's row, above or below the box of the person whose sibling they are. */
export const siblingHeight = 32;
/** The space between the boxes of one person's stack, and between a person's box and their siblings' rows. */
const stackGap = 8;
/** The space between siblings, doubled between cousins, on both sides of the root. */
const rowGap = 16;
const columnGap = 48;
/**
 * A toggle stands clear of its box, in the middle of the gap to the next generation, where the line to that
 * generation forks: `toggleReach` is how far its centre is from the box's edge, and `toggleSize` its width and height.
 * Upward it is level with the middle of the box. Downward it is level with the point the children are centred on,
 * between the person and their partner, which is where the children's line leaves the one joining those two.
 */
const toggleReach = columnGap / 2;
const toggleSize = 28;
/**
 * A person's sibling rows join an upright line of their own, this far right of the column, which the person's line to
 * their parents crosses. It stands clear of the toggles, and apart from the upright where that line forks: every
 * person of a generation forks at the same place across the gap, and a fork reaches up and down to the parents in the
 * next column, so rows joined there could run into the fork of the person above or below.
 */
const siblingReach = 4;
/**
 * The siblings toggle stands under the one for the parents, on the upright where the line to them forks: this far
 * below the middle of the box, which leaves a gap under the parents toggle.
 */
const siblingToggleDrop = 28;
const padding = 32;

/** The key of the root's or an ancestor's box, by their slot. */
export function ancestorKey(slot: number): string {
  return slot === 1 ? 'root' : `up:${slot}`;
}

/** How far apart two generations sit, on either side of the root. */
const ancestorPitch = boxWidth + columnGap;

/** A toggle that shows or hides more of the tree beside a box. */
export interface Toggle {
  direction: Direction;
  open: boolean;
  /** For the siblings toggle, how many siblings it shows or hides. */
  count?: number;
  /** How far the toggle's centre is right of the left of its box, and below its top. */
  x: number;
  y: number;
}

interface Placed {
  key: string;
  /** The left and top of the node, from the top left of the chart. */
  x: number;
  y: number;
  width: number;
  height: number;
}

/**
 * A person's box, or for a sibling their row. `slot` is set for the root and ancestors; `relation` for a partner and
 * a sibling.
 */
export interface PersonNode extends Placed {
  kind: 'person';
  side: 'root' | 'up' | 'down' | 'partner' | 'sibling';
  person: TreePersonView;
  slot?: PedigreeSlotView;
  /** The box's accessible name. */
  name: string;
  moreParents: number;
  toggles: Toggle[];
  /**
   * A partner's tie to the person above them, "Spouse of Antonio Alagon" or "Co-parent with Antonio Alagon", and a
   * sibling's to the person beside them, "Sibling of Antonio Alagon".
   */
  relation?: string;
}

/** A missing parent's place, or both parents' when neither is recorded: a button to add one. */
export interface AddNode extends Placed {
  kind: 'add';
  action: AddAction;
}

/** The slot of a family whose other parent is not recorded, below the person, with the family's children joined to it. */
export interface UnrecordedNode extends Placed {
  kind: 'unrecorded';
}

export type TreeNode = PersonNode | AddNode | UnrecordedNode;

export interface TreeLayout {
  /**
   * Every node in reading order: the root, the ancestors by slot, each followed by their siblings in birth order, then
   * the root's partners and the descendants depth first, each person followed by their partners.
   */
  nodes: TreeNode[];
  /**
   * The connectors, as SVG path data: one from each person to their parents, one joining a person's sibling rows to
   * that line, one per family to its children, a dashed
   * one, `missing`, to each missing parent's place, and a short one out to each closed toggle.
   */
  links: TreeLink[];
  width: number;
  height: number;
  /** The root box, to centre the view on. */
  root: PersonNode;
}

export interface TreeLink {
  key: string;
  path: string;
  missing?: boolean;
}

type UpDatum = { kind: 'person'; slot: PedigreeSlotView } | { kind: 'add'; action: AddAction };

/** The height `count` sibling rows take above or below a box, each with the gap that parts it from the next. */
function rowsHeight(count: number): number {
  return count * (siblingHeight + stackGap);
}
/** A descendant and the stack of partners under them; `family` is the index of their parent's family they belong to. */
type DownDatum = { node: DescendantView; parent: TreePersonView | null; path: string; family: number };

interface Point {
  x: number;
  y: number;
}

/**
 * One line joining every point to an upright line at `spineX`: the top and bottom points' runs and the upright
 * between them as one stroke, so its corners join, and a run in from each other point. Drawn as a single path, each
 * stretch is painted once, however many people it serves.
 */
function fork(spineX: number, ends: readonly Point[]): string {
  const sorted = [...ends].sort((a, b) => a.y - b.y);
  const top = sorted[0];
  const bottom = sorted[sorted.length - 1];
  const runs = sorted.slice(1, -1).map((p) => `M${p.x},${p.y}H${spineX}`);
  return `M${top.x},${top.y}H${spineX}V${bottom.y}H${bottom.x}${runs.join('')}`;
}

/** A family's line to its children: where it meets the boxes it joins, and its children's boxes. */
interface FamilyLine {
  key: string;
  joined: Point[];
  children: Point[];
}

/**
 * A person's families in the order their uprights stand across the gap, nearest the children first. A family's runs
 * to its own boxes pass every upright farther from the children than its own, and its children's runs every upright
 * nearer to them, so wherever one of those uprights spans such a run's height, the lines cross and the child reads as
 * the other family's too. Of two families, one order always crosses nothing: a later family's children above an
 * earlier family's boxes put it nearer the children, and an earlier family's children below a later family's boxes
 * put that one nearer. Otherwise the families keep their order, the first nearest.
 */
function uprightOrder(families: readonly FamilyLine[]): FamilyLine[] {
  const spans = families.map((family) => {
    const ys = [...family.joined, ...family.children].map((p) => p.y);
    return { top: Math.min(...ys), bottom: Math.max(...ys) };
  });
  const within = (p: Point, f: number) => p.y >= spans[f].top && p.y <= spans[f].bottom;
  // Whether the lines cross with `near`'s upright nearer the children than `far`'s.
  const crosses = (near: number, far: number) =>
    families[near].joined.some((p) => within(p, far)) || families[far].children.some((p) => within(p, near));
  // nearer[f] holds the families whose uprights must stand nearer the children than f's.
  const nearer = families.map(() => new Set<number>());
  families.forEach((_, f) => {
    for (let g = f + 1; g < families.length; g++) {
      if (crosses(f, g) && !crosses(g, f)) {
        nearer[f].add(g);
      } else if (crosses(g, f) && !crosses(f, g)) {
        nearer[g].add(f);
      }
    }
  });
  // The first family not yet placed whose nearer families all are; with none, as a guard, the first not yet placed.
  const placed = new Set<number>();
  while (placed.size < families.length) {
    const waiting = families.map((_, f) => f).filter((f) => !placed.has(f));
    placed.add(waiting.find((f) => [...nearer[f]].every((g) => placed.has(g))) ?? waiting[0]);
  }
  return [...placed].map((f) => families[f]);
}

/** The middle of a node's left or right edge, where a line meets it. */
function edgeMiddle(node: Placed, side: 'left' | 'right'): Point {
  return { x: side === 'left' ? node.x : node.x + node.width, y: node.y + node.height / 2 };
}

/** The boxes in a family's slot under the person: one per co-parent, or one dashed box (`null`) when none is recorded. */
function partnerSlot(family: DescentFamilyView): (TreePersonView | null)[] {
  return family.coParents.length > 0 ? family.coParents : [null];
}

/** Where a box stands in a person's stack, from the stack's top. */
interface StackBox {
  top: number;
  height: number;
}

/** The boxes of a person's stack, from its top: their own, then every family's partner boxes in family order. */
function stackBoxes(node: DescendantView): StackBox[] {
  const boxes: StackBox[] = [{ top: 0, height: boxHeight }];
  for (const family of node.families) {
    for (const _ of partnerSlot(family)) {
      const above = boxes[boxes.length - 1];
      boxes.push({ top: above.top + above.height + stackGap, height: partnerHeight });
    }
  }
  return boxes;
}

/** The height of a person's stack: their box with their partners' boxes under it. */
function stackHeight(node: DescendantView): number {
  const bottom = stackBoxes(node).at(-1)!;
  return bottom.top + bottom.height;
}

/**
 * The boxes each family's children are joined to, by family, as indexes into `stackBoxes`: the family's partner
 * boxes, with the person's own box first when they have only the one family (with more, a line to the person would
 * merge every family's children into one). Null for a family with no children.
 */
function joinedBoxes(node: DescendantView): (number[] | null)[] {
  let next = 1;
  return node.families.map((family) => {
    const partners = partnerSlot(family).map(() => next++);
    if (family.children.length === 0) {
      return null;
    }
    return node.families.length === 1 ? [0, ...partners] : partners;
  });
}

/**
 * The point a person's children are centred on, from the top of their stack: the middle of the boxes a family's
 * children join. With several families, it is halfway between the first and the last family that has children, as
 * the children are centred from the first to the last.
 */
function joinMiddle(node: DescendantView): number {
  const boxes = stackBoxes(node);
  const middle = (i: number) => boxes[i].top + boxes[i].height / 2;
  const middles = joinedBoxes(node)
    .filter((joined) => joined !== null)
    .map((joined) => (middle(joined[0]) + middle(joined[joined.length - 1])) / 2);
  return middles.length === 0 ? middle(0) : (middles[0] + middles[middles.length - 1]) / 2;
}

/**
 * Places the root's ancestors to its right, each father above his child's mother, and its descendants to its left,
 * one generation per column on both sides. Under the root and each descendant stand their partners, one box per
 * family's other parent (a dashed one where it is not recorded), and each family's children hang from that box, and
 * from the person's too when they have only the one family, as a child's line forks to both parents. Both
 * sides are laid out as tidy trees, so a branch opened deep on one side does not spread the rest of the tree apart.
 * With `canAdd`, each end of line on the ancestors' side has a button to add a parent there.
 *
 * `siblings` holds the rows of each person whose siblings are shown. They stand in the person's column, those born
 * before them above their box and those after below it, under the root's partners for the root, and join an upright
 * line of their own beside the column, which the person's line to their parents crosses. A person with no parent
 * drawn shows none.
 */
export function layoutTree(
  slots: ReadonlyMap<number, PedigreeSlotView>,
  descendants: DescendantView,
  canAdd: boolean,
  siblings: ReadonlyMap<string, TreeSiblingRows> = new Map(),
): TreeLayout {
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
    const adds = canAdd ? addActionsFor(datum.slot, slots) : [];
    for (const parent of [n * 2, n * 2 + 1]) {
      const slot = slots.get(parent);
      const add = adds.find((a) => a.slot === parent);
      if (slot) {
        result.push({ kind: 'person', slot });
      } else if (add) {
        result.push({ kind: 'add', action: add });
      }
    }
    return result;
  };
  const noRows: TreeSiblingRows = { before: [], after: [] };
  const rowsOf = (slot: PedigreeSlotView): TreeSiblingRows => (offersSiblings(slot, slots) ? siblings.get(slot.personId) : undefined) ?? noRows;
  // How far an ancestor's node reaches above and below its middle, with the sibling rows on that side.
  const upAbove = (datum: UpDatum) => (datum.kind === 'person' ? boxHeight / 2 + rowsHeight(rowsOf(datum.slot).before.length) : addHeight / 2);
  const upBelow = (datum: UpDatum) => (datum.kind === 'person' ? boxHeight / 2 + rowsHeight(rowsOf(datum.slot).after.length) : addHeight / 2);
  // Separation is in pixels, as on the descendants' side, so an add button takes no more room than it needs and
  // sibling rows push only the neighbour on their side away. d3 passes neighbours in either order; depth-first order
  // puts the upper of two in one generation first.
  const upTree = hierarchy<UpDatum>({ kind: 'person', slot: rootSlot }, upChildren);
  const upOrder = new Map<HierarchyNode<UpDatum>, number>();
  upTree.eachBefore((node) => upOrder.set(node, upOrder.size));
  const up = tree<UpDatum>()
    .nodeSize([1, ancestorPitch])
    .separation((a, b) => {
      const [upper, lower] = upOrder.get(a)! < upOrder.get(b)! ? [a, b] : [b, a];
      return upBelow(upper.data) + upAbove(lower.data) + (a.parent === b.parent ? rowGap : 2 * rowGap);
    })(upTree);

  // Descendants: one hierarchy node per person's whole stack, its children every family's children in family order.
  // d3 centres a parent's point between its first and last child's, so each stack's point is chosen to make that line
  // the children's own boxes up with the boxes their lines join: a child's point sits as far from the middle of their
  // own box as their parent's sits from the middle of the boxes the children join. The root's point is the middle of
  // its box. Separation is in pixels, from the point of the stack above down to its bottom and from the top of the
  // stack below down to its point, so neighbouring stacks of any height stay apart.
  const downChildren = (datum: DownDatum): DownDatum[] =>
    datum.node.families.flatMap((family, f) =>
      family.children.map((node, i) => ({ node, parent: datum.node.person, path: `${datum.path}.${f}.${i}`, family: f })),
    );
  const downTree = hierarchy<DownDatum>({ node: descendants, parent: null, path: '0', family: 0 }, downChildren);
  const point = new Map<HierarchyNode<DownDatum>, number>();
  const order = new Map<HierarchyNode<DownDatum>, number>();
  downTree.eachBefore((node) => {
    const parent = node.parent;
    point.set(node, parent ? point.get(parent)! - joinMiddle(parent.data.node) + boxHeight / 2 : boxHeight / 2);
    order.set(node, order.size);
  });
  const down = tree<DownDatum>()
    .nodeSize([1, ancestorPitch])
    .separation((a, b) => {
      // d3 passes neighbours in either order; depth-first order puts the upper of two in one generation first.
      const [upper, lower] = order.get(a)! < order.get(b)! ? [a, b] : [b, a];
      const below = stackHeight(upper.data.node) - point.get(upper)!;
      return below + point.get(lower)! + (a.parent === b.parent ? rowGap : 2 * rowGap);
    })(downTree);

  const nodes: TreeNode[] = [];
  const links: TreeLink[] = [];
  const centreY = (node: { x: number }) => node.x;

  // The root, shared by both sides.
  const root: PersonNode = {
    kind: 'person',
    side: 'root',
    key: ancestorKey(1),
    person: rootSlot,
    slot: rootSlot,
    name: ancestorName(rootSlot, undefined),
    moreParents: rootSlot.moreParents,
    toggles: upToggles(rootSlot, slots, siblings).concat(downToggles(descendants)),
    x: -boxWidth / 2,
    y: -boxHeight / 2,
    width: boxWidth,
    height: boxHeight,
  };
  nodes.push(root);

  // A person's sibling rows, by the person's slot: those before stacked up from the box, those after down from what
  // stands under it, which is `below` under the top of the box.
  const rowsAt = new Map<number, PersonNode[]>();
  const placeRows = (box: PersonNode, slot: PedigreeSlotView, below: number): PersonNode[] => {
    const { before, after } = rowsOf(slot);
    const row = (person: TreePersonView, y: number): PersonNode => ({
      kind: 'person',
      side: 'sibling',
      key: `sibling:${slot.number}:${person.personId}`,
      person,
      name: siblingName(person, slot),
      moreParents: 0,
      toggles: [],
      relation: siblingRelation(slot),
      x: box.x,
      y,
      width: boxWidth,
      height: siblingHeight,
    });
    const rows = [
      ...before.map((person, i) => row(person, box.y - rowsHeight(before.length - i))),
      ...after.map((person, i) => row(person, box.y + below + stackGap + rowsHeight(i))),
    ];
    rowsAt.set(slot.number, rows);
    return rows;
  };
  nodes.push(...placeRows(root, rootSlot, stackHeight(descendants)));

  const ancestors: TreeNode[] = [];
  const placedUp = new Map<HierarchyPointNode<UpDatum>, TreeNode>([[up, root]]);
  for (const node of up.descendants()) {
    if (node.depth === 0) {
      continue;
    }
    const datum = node.data;
    const left = node.depth * ancestorPitch - boxWidth / 2;
    const childNode = node.parent!;
    if (datum.kind === 'person') {
      const child = childNode.data.kind === 'person' ? childNode.data.slot : undefined;
      ancestors.push({
        kind: 'person',
        side: 'up',
        key: ancestorKey(datum.slot.number),
        person: datum.slot,
        slot: datum.slot,
        name: ancestorName(datum.slot, child),
        moreParents: datum.slot.moreParents,
        toggles: upToggles(datum.slot, slots, siblings),
        x: left,
        y: centreY(node) - boxHeight / 2,
        width: boxWidth,
        height: boxHeight,
      });
      placeRows(ancestors[ancestors.length - 1] as PersonNode, datum.slot, boxHeight);
    } else {
      ancestors.push({
        kind: 'add',
        key: `add:${datum.action.slot}`,
        action: datum.action,
        x: left,
        y: centreY(node) - addHeight / 2,
        width: addWidth,
        height: addHeight,
      });
    }
    placedUp.set(node, ancestors[ancestors.length - 1]);
  }
  // One line from each person to their parents, forking halfway across the gap. A missing parent's button gets its
  // own dashed line from the fork, or from the person when no parent is drawn, so no stretch is drawn twice. The
  // person's sibling rows join their own upright, which reaches the person's line and so the fork.
  for (const node of up.descendants()) {
    if (!node.children || node.data.kind !== 'person') {
      continue;
    }
    const from = edgeMiddle(placedUp.get(node)!, 'right');
    const spineX = from.x + columnGap / 2;
    const parents = node.children.filter((c) => c.data.kind === 'person').map((c) => edgeMiddle(placedUp.get(c)!, 'left'));
    if (parents.length > 0) {
      links.push({ key: `up:${node.data.slot.number}`, path: fork(spineX, [from, ...parents]) });
      const rows = (rowsAt.get(node.data.slot.number) ?? []).map((row) => edgeMiddle(row, 'right'));
      if (rows.length > 0) {
        const rowsX = from.x + siblingReach;
        links.push({ key: `siblings:${node.data.slot.number}`, path: fork(rowsX, [...rows, { x: rowsX, y: from.y }]) });
      }
    }
    for (const add of node.children) {
      if (add.data.kind !== 'add') {
        continue;
      }
      const to = edgeMiddle(placedUp.get(add)!, 'left');
      const path = parents.length > 0 ? `M${spineX},${from.y}V${to.y}H${to.x}` : fork(spineX, [from, to]);
      links.push({ key: `add:${add.data.action.slot}`, path, missing: true });
    }
  }
  // A closed toggle has no line through it, so a short one joins it to its box.
  for (const node of up.descendants()) {
    const box = placedUp.get(node)!;
    if (box.kind === 'person' && box.toggles.some((t) => t.direction === 'up' && !t.open)) {
      const from = edgeMiddle(box, 'right');
      links.push({ key: `toggle:${box.key}:up`, path: `M${from.x},${from.y}H${from.x + toggleReach}` });
    }
  }
  const slotOf = (node: TreeNode) => (node.kind === 'person' ? node.slot!.number : node.kind === 'add' ? node.action.slot : 0);
  nodes.push(...ancestors.sort((a, b) => slotOf(a) - slotOf(b)).flatMap((a) => [a, ...(rowsAt.get(slotOf(a)) ?? [])]));

  // Descendants, depth first. d3 places each stack's point at `x`; everything moves so the root's box, the top of its
  // own stack, keeps its centre at 0. A person k generations down sits k pitches left of the root, their partners
  // under them.
  const stackTop = (node: HierarchyPointNode<DownDatum>) => node.x - point.get(node)! - down.x;
  /**
   * One line per family that has children, by family: the boxes `joinedBoxes` gives and each child's box. A person's
   * families are gathered with the left of the person's column, as their uprights are placed once every child is.
   */
  const groups: { left: number; families: FamilyLine[] }[] = [];
  const familiesOf = new Map<HierarchyPointNode<DownDatum>, (FamilyLine | null)[]>();
  down.eachBefore((node) => {
    const datum = node.data;
    const left = -node.depth * ancestorPitch - boxWidth / 2;
    const top = stackTop(node);
    const person = datum.node.person;
    // The person's own box: the root's, already placed, or a descendant's, placed here.
    let self: PersonNode = root;
    if (node.depth > 0) {
      self = {
        kind: 'person',
        side: 'down',
        key: `down:${datum.path}`,
        person,
        name: descendantName(person, datum.parent!),
        moreParents: 0,
        toggles: downToggles(datum.node),
        x: left,
        y: top,
        width: boxWidth,
        height: boxHeight,
      };
      nodes.push(self);
      familiesOf.get(node.parent!)![datum.family]!.children.push(edgeMiddle(self, 'right'));
    }
    const offsets = stackBoxes(datum.node);
    const stack: Placed[] = [self];
    datum.node.families.forEach((family, f) => {
      const relation = partnerRelation(person, family);
      partnerSlot(family).forEach((partner, i) => {
        const place = { x: left, y: top + offsets[stack.length].top, width: boxWidth, height: partnerHeight };
        const box: PersonNode | UnrecordedNode = partner
          ? {
              kind: 'person',
              side: 'partner',
              key: `partner:${datum.path}.${f}.${i}`,
              person: partner,
              name: partnerName(partner, person, family),
              moreParents: 0,
              toggles: [],
              relation,
              ...place,
            }
          : { kind: 'unrecorded', key: `unrecorded:${datum.path}.${f}`, ...place };
        nodes.push(box);
        stack.push(box);
      });
    });
    const lines = joinedBoxes(datum.node).map((boxes, f): FamilyLine | null =>
      boxes && { key: `family:${datum.path}.${f}`, joined: boxes.map((i) => edgeMiddle(stack[i], 'left')), children: [] },
    );
    familiesOf.set(node, lines);
    // Likewise on this side.
    if (downToggles(datum.node).some((t) => !t.open)) {
      const from = edgeMiddle(self, 'left');
      links.push({ key: `toggle:${self.key}:down`, path: `M${from.x},${from.y}H${from.x - toggleReach}` });
    }
    groups.push({ left, families: lines.filter((line) => line !== null) });
  });
  // Several families' uprights stand apart across the gap, in the order `uprightOrder` gives, so each reads as its own.
  for (const { left, families } of groups) {
    uprightOrder(families).forEach((family, rank) => {
      const spineX = left - columnGap + (columnGap * (rank + 1)) / (families.length + 1);
      links.push({ key: family.key, path: fork(spineX, [...family.joined, ...family.children]) });
    });
  }

  // Move everything so the chart starts at the padding.
  const bounds = boundsOf([...nodes, ...nodes.flatMap(toggleAreas)])!;
  const minX = bounds.x - padding;
  const minY = bounds.y - padding;
  for (const node of nodes) {
    node.x -= minX;
    node.y -= minY;
  }
  return {
    nodes,
    links: links.map((l) => ({ ...l, path: shift(l.path, -minX, -minY) })),
    width: bounds.width + 2 * padding,
    height: bounds.height + 2 * padding,
    root,
  };
}

/**
 * The toggles beside an ancestor or the root: one for those who have parents, which shows or hides them, open once
 * they are drawn, and under it one for those who offer siblings, open once their rows are drawn.
 */
function upToggles(slot: PedigreeSlotView, slots: ReadonlyMap<number, PedigreeSlotView>, siblings: ReadonlyMap<string, TreeSiblingRows>): Toggle[] {
  const open = slots.has(slot.number * 2) || slots.has(slot.number * 2 + 1);
  const toggles: Toggle[] = open || canExpandUp(slot) ? [{ direction: 'up', open, x: boxWidth + toggleReach, y: boxHeight / 2 }] : [];
  if (offersSiblings(slot, slots)) {
    toggles.push({
      direction: 'siblings',
      open: siblings.has(slot.personId),
      count: slot.siblings,
      x: boxWidth + toggleReach,
      y: boxHeight / 2 + siblingToggleDrop,
    });
  }
  return toggles;
}

/** The toggle beside a descendant or the root who has children, which shows or hides them: open once their families are drawn. */
function downToggles(node: DescendantView): Toggle[] {
  return node.childrenBeyond ? [{ direction: 'down', open: node.families.length > 0, x: -toggleReach, y: joinMiddle(node) }] : [];
}

/** Moves every absolute coordinate in path data made of M, H and V commands, as `fork` makes. */
function shift(path: string, dx: number, dy: number): string {
  return path.replace(/([MHV])(-?[\d.]+)(?:,(-?[\d.]+))?/g, (_, command: string, a: string, b?: string) => {
    if (command === 'M') {
      return `M${Number(a) + dx},${Number(b) + dy}`;
    }
    return command === 'H' ? `H${Number(a) + dx}` : `V${Number(a) + dy}`;
  });
}

/** Where a box's toggles stand, so the chart has room for the ones past its outermost boxes. */
function toggleAreas(node: TreeNode): Area[] {
  if (node.kind !== 'person') {
    return [];
  }
  return node.toggles.map((t) => ({
    x: node.x + t.x - toggleSize / 2,
    y: node.y + t.y - toggleSize / 2,
    width: toggleSize,
    height: toggleSize,
  }));
}

/** The smallest area holding every one of `areas`, or null when there are none. */
export function boundsOf(areas: readonly Area[]): Area | null {
  if (areas.length === 0) {
    return null;
  }
  const left = Math.min(...areas.map((a) => a.x));
  const top = Math.min(...areas.map((a) => a.y));
  const right = Math.max(...areas.map((a) => a.x + a.width));
  const bottom = Math.max(...areas.map((a) => a.y + a.height));
  return { x: left, y: top, width: right - left, height: bottom - top };
}
