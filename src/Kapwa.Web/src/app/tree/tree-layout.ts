import { HierarchyNode, HierarchyPointNode, hierarchy, tree } from 'd3-hierarchy';
import { DescendantView, DescentFamilyView, PedigreeSlotView, TreePersonView } from '../core/models';
import type { Area } from './pan-zoom';
import { shiftPath } from './shift-path';
import { canExpandUp, familyKey, offersSiblings } from './tree-data';
import { AddAction, addActionsFor, ancestorName, descendantName, partnerName, siblingName } from './tree-lines';

/** The sizes of the boxes the layout places, in CSS pixels before zoom. */
export interface TreeSizes {
  /** The width of a column and of what stands in it. */
  boxWidth: number;
  /** A person's box, and the dashed one of an other parent not recorded. */
  boxHeight: number;
  /** A row of one line: a sibling's, the siblings toggle, and the button in a missing parent's place. */
  rowHeight: number;
}
export const wideSizes: TreeSizes = { boxWidth: 256, boxHeight: 72, rowHeight: 32 };
/**
 * On a phone a box is little more than a third of the screen's width, so the tree centred on someone shows that there
 * are people on both sides. It has no photo, and its rows are taller, for fingers.
 */
export const narrowSizes: TreeSizes = { boxWidth: 144, boxHeight: 68, rowHeight: 36 };
/** The space between the siblings toggle and the siblings' rows. */
const stackGap = 8;
/** The space between siblings and between partners, doubled between cousins, on both sides of the root. */
const rowGap = 20;
const columnGap = 48;
/**
 * A toggle for parents or children stands in the middle of the gap to the next generation, on the upright of the line
 * to that generation: `toggleReach` is how far its centre is from the box's edge, and `toggleSize` its width and height.
 */
const toggleReach = columnGap / 2;
const toggleSize = 28;
/**
 * How far a couple's band reaches past their boxes on every side. Two bands one under the other keep `rowGap` less
 * twice this between them, and a band stays clear of the toggles beside its boxes.
 */
const bandReach = 6;
/** The space between a person's box and their siblings toggle, which stands outside the band. */
const siblingsGap = bandReach + stackGap;
/**
 * A person's sibling rows join an upright line of their own, this far right of the column, which ends at the person's
 * line to their parents. It stands between the couple's band and the toggles, and apart from the upright where that
 * line forks: every person of a generation forks at the same place across the gap, and a fork reaches up and down to
 * the parents in the next column, so rows joined there could run into the fork of the person above or below.
 */
const siblingReach = 8;
const padding = 32;

/** The key of the root's or an ancestor's box, by their slot. */
export function ancestorKey(slot: number): string {
  return slot === 1 ? 'root' : `up:${slot}`;
}

/**
 * A toggle that shows or hides more of the tree: a round one beside a box for the parents or the children, or for the
 * siblings a row above or below the box, as wide as it, between the box and where their rows come.
 */
export type Toggle = BranchToggle | SiblingsToggle;

interface ToggleBase {
  /** Whose parents, children or siblings it shows or hides. */
  person: TreePersonView;
  open: boolean;
  /** How far the toggle's left is right of the left of its box, and its top below the top of the box. */
  x: number;
  y: number;
  width: number;
  height: number;
}

interface BranchToggle extends ToggleBase {
  direction: 'up' | 'down';
  /**
   * Set when it is for the children of one of the person's several families, by `familyKey`, with the other parents and
   * the person of a possible match whose family it is.
   */
  family?: { key: string } & Pick<DescentFamilyView, 'coParents' | 'throughMatch'>;
}

export interface SiblingsToggle extends ToggleBase {
  direction: 'siblings';
  /** How many siblings it shows or hides. */
  count: number;
  family?: undefined;
}

interface Placed {
  key: string;
  /** The left and top of the node, from the top left of the chart. */
  x: number;
  y: number;
  width: number;
  height: number;
}

interface Drawn extends Placed {
  toggles: Toggle[];
}

/**
 * A person's box, or for a sibling their row. `slot` is set for the root and ancestors.
 */
export interface PersonNode extends Drawn {
  kind: 'person';
  side: 'root' | 'up' | 'down' | 'partner' | 'sibling';
  person: TreePersonView;
  slot?: PedigreeSlotView;
  /** The box's accessible name. */
  name: string;
  moreParents: number;
  /** Set on a partner the person has only if they are someone else: no line says so of a couple with no children. */
  possible?: boolean;
}

/** A missing parent's place, or both parents' when neither is recorded: a button to add one. */
export interface AddNode extends Drawn {
  kind: 'add';
  action: AddAction;
}

/** The slot of a family whose other parent is not recorded, below the person, with the family's children joined to it. */
export interface UnrecordedNode extends Drawn {
  kind: 'unrecorded';
}

export type TreeNode = PersonNode | AddNode | UnrecordedNode;

/**
 * The background shared by the boxes of a person and all their partners, or of a father and mother, which shows who is
 * a couple. Lines join only parents and children, so partners who stand far apart need nothing else between them.
 */
export type TreeBand = Placed;

export interface TreeLayout {
  /**
   * Every node in reading order: the root, the ancestors by slot, each followed by their siblings in birth order, then
   * the root's partners and the descendants depth first, each person followed by their partners.
   */
  nodes: TreeNode[];
  /** One behind each couple, or person with several partners. No other box stands in one. */
  bands: TreeBand[];
  /**
   * The connectors, as SVG path data: one from each person to their parents, one joining a person's sibling rows to
   * that line, one per family to its children, a dashed one, `missing`, to each missing parent's place, and a short
   * one out to each closed toggle. Parents and families someone has only through a possible match have lines of their
   * own, `possible`, which are dashed too.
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
  /** Set on a line that holds only if two people who may be the same person are. */
  possible?: boolean;
}

type UpDatum = { kind: 'person'; slot: PedigreeSlotView } | { kind: 'add'; action: AddAction };

/** The height the siblings toggle and `count` siblings' rows take above or below a box, with the gap that parts them from it. */
function siblingsHeight(count: number, { rowHeight }: TreeSizes): number {
  return siblingsGap + rowHeight + count * (stackGap + rowHeight);
}

/**
 * Whether a person's siblings, with their toggle, stand under their box rather than over it. It is the side away from
 * their partner, so that a couple stays together: a mother stands under the father, and everyone else has their
 * partners, or the mother, under them.
 */
function siblingsBelow(slot: PedigreeSlotView): boolean {
  return slot.number > 1 && slot.number % 2 === 1;
}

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

/** The band behind boxes that stand in one column, from the first down to the last. */
function bandBehind(key: string, first: Placed, last: Placed): TreeBand {
  return {
    key,
    x: first.x - bandReach,
    y: first.y - bandReach,
    width: first.width + 2 * bandReach,
    height: last.y + last.height - first.y + 2 * bandReach,
  };
}

/** The middle of a node's left or right edge, where a line meets it. */
function edgeMiddle(node: Placed, side: 'left' | 'right'): Point {
  return { x: side === 'left' ? node.x : node.x + node.width, y: node.y + node.height / 2 };
}

/** The boxes in a family's slot under the person: one per co-parent, or one dashed box (`null`) when none is recorded. */
function partnerSlot(family: DescentFamilyView): (TreePersonView | null)[] {
  return family.coParents.length > 0 ? family.coParents : [null];
}

/** How far a person's branch reaches above and below the middle of their box, in one lane. */
interface Extent {
  top: number;
  bottom: number;
}

/**
 * How far a branch reaches in each lane going out from the root: a column of boxes, then the gap beside it where the
 * uprights and toggles stand, then the next column, and so on. A lane it has nothing in is left out.
 */
type Lanes = (Extent | undefined)[];

/** Someone on the descendants' side and all below them, with each place measured down from the middle of their box. */
interface Branch {
  node: DescendantView;
  families: BranchFamily[];
  lanes: Lanes;
}

interface BranchFamily {
  family: DescentFamilyView;
  /** The middles of the other parents' boxes, or of the dashed one when none is recorded. */
  partners: number[];
  /** The middles of the boxes the children's line joins: the partners', and the person's too when this is their one family. */
  joined: number[];
  /** The middle of those, where the toggle stands and which the children are centred on. */
  middle: number;
  children: { at: number; branch: Branch }[];
}

/** Widens a lane so that it holds `top` to `bottom`. */
function widen(lanes: Lanes, lane: number, top: number, bottom: number): void {
  const held = lanes[lane];
  lanes[lane] = held ? { top: Math.min(held.top, top), bottom: Math.max(held.bottom, bottom) } : { top, bottom };
}

/** Widens `lanes` so that they hold `added`, `down` lower and `out` lanes further out. */
function widenBy(lanes: Lanes, added: Lanes, down: number, out: number): void {
  added.forEach((extent, lane) => extent && widen(lanes, lane + out, extent.top + down, extent.bottom + down));
}

/**
 * How far below `upper` the branch `lower` must stand for them to keep clear in every lane. Cousins' boxes stand twice
 * as far apart as those of the nearest generation, and two families' uprights as far as siblings.
 */
function clearance(upper: Lanes, lower: Lanes): number {
  let distance = 0;
  upper.forEach((above, lane) => {
    const below = lower[lane];
    if (above && below) {
      const gap = lane > 0 && lane % 2 === 0 ? 2 * rowGap : rowGap;
      distance = Math.max(distance, above.bottom - below.top + gap);
    }
  });
  return distance;
}

/**
 * Places branches one under another, the first at 0, each clear of every other and those with room to spare midway
 * between as high and as low as they can stand. Every place is a whole number of steps, and the last an even number.
 */
function spread(branches: readonly Lanes[], step: number): number[] {
  const last = branches.length - 1;
  // Counted in steps.
  const apart = (upper: number, lower: number) => Math.ceil(clearance(branches[upper], branches[lower]) / step);
  const highest = branches.map(() => 0);
  for (let i = 1; i <= last; i++) {
    for (let above = 0; above < i; above++) {
      highest[i] = Math.max(highest[i], highest[above] + apart(above, i));
    }
  }
  const end = 2 * Math.ceil(highest[last] / 2);
  const lowest = branches.map(() => end);
  for (let i = last - 1; i >= 0; i--) {
    for (let below = i + 1; below <= last; below++) {
      lowest[i] = Math.min(lowest[i], lowest[below] - apart(i, below));
    }
  }
  return branches.map((_, i) => (i === last ? end : Math.floor((highest[i] + lowest[i]) / 2)) * step);
}

/**
 * Lays out a person's branch. With one family, the partners stand under the person and the children are centred on
 * them all. With several, each family is laid out by itself, its partners centred on its children, and the families
 * stand one under another with the person over the first one's partners, so each keeps to its own height and no
 * family's line passes another's.
 */
function layBranch(node: DescendantView, sizes: TreeSizes): Branch {
  const { boxHeight } = sizes;
  const row = boxHeight + rowGap;
  const single = node.families.length === 1;

  /** A family with its places measured from the middle of the first box in it, the person's when it is their only one. */
  const layFamily = (family: DescentFamilyView): { placed: BranchFamily; lanes: Lanes } => {
    const partners = partnerSlot(family).map((_, i) => (single ? i + 1 : i) * row);
    const joined = single ? [0, ...partners] : partners;
    const middle = (joined[0] + joined[joined.length - 1]) / 2;
    const branches = family.children.map((child) => layBranch(child, sizes));
    // In steps of half a row, a row being a box and its gap, the middle of the children is on a half row too: a parent
    // is then level with a child or at least half a row off, never a few pixels.
    const places = branches.length > 0 ? spread(branches.map((b) => b.lanes), row / 2) : [];
    const top = middle - (places.at(-1) ?? 0) / 2;
    const children = branches.map((branch, i) => ({ at: top + places[i], branch }));

    const lanes: Lanes = [];
    widen(lanes, 0, joined[0] - boxHeight / 2, joined[joined.length - 1] + boxHeight / 2);
    if (children.length > 0 || family.closed) {
      widen(lanes, 1, middle - toggleSize / 2, middle + toggleSize / 2);
      const ends = [...joined, ...children.map((c) => c.at)];
      widen(lanes, 1, Math.min(...ends), Math.max(...ends));
    }
    children.forEach(({ at, branch }) => widenBy(lanes, branch.lanes, at, 2));
    return { placed: { family, partners, joined, middle, children }, lanes };
  };

  const lanes: Lanes = [];
  widen(lanes, 0, -boxHeight / 2, boxHeight / 2);
  if (node.families.length === 0) {
    if (node.childrenBeyond) {
      widen(lanes, 1, -toggleSize / 2, toggleSize / 2);
    }
    return { node, families: [], lanes };
  }
  const laid = node.families.map(layFamily);
  // No family's line to its children joins another family's boxes, so these need no half rows and are placed to the pixel.
  const starts = spread(laid.map((f) => f.lanes), 1);
  const families = laid.map(({ placed, lanes: own }, f): BranchFamily => {
    const down = starts[f] + (single ? 0 : row);
    widenBy(lanes, own, down, 0);
    return {
      family: placed.family,
      partners: placed.partners.map((y) => y + down),
      joined: placed.joined.map((y) => y + down),
      middle: placed.middle + down,
      children: placed.children.map(({ at, branch }) => ({ at: at + down, branch })),
    };
  });
  return { node, families, lanes };
}

/**
 * Places the root's ancestors to its right, each father above his child's mother, and its descendants to its left,
 * one generation per column on both sides. Under the root and each descendant stand their partners, one box per
 * family's other parent (a dashed one where it is not recorded). A person's one family hangs from the couple, as a
 * child's line forks to both parents; each of several hangs from its other parent, who stands level with the children.
 * A band behind each couple, on both sides, shows who belongs together.
 * Both sides are laid out as tidy trees, so a branch opened deep on one side does not spread the rest of the tree apart.
 * With `canAdd`, each end of line on the ancestors' side has a button to add a parent there.
 *
 * `siblings` holds the siblings to show of each person whose siblings are shown, in birth order. Their rows stand in
 * the person's column in that order, all of them on the side `siblingsBelow` gives, and join an upright line of their
 * own beside the column, which ends at the person's line to their parents. A person with no parent drawn shows none.
 * The toggle for them stands between the box and the rows, so it stays where it is when they open.
 */
export function layoutTree(
  slots: ReadonlyMap<number, PedigreeSlotView>,
  descendants: DescendantView,
  canAdd: boolean,
  siblings: ReadonlyMap<string, TreePersonView[]> = new Map(),
  sizes: TreeSizes = wideSizes,
): TreeLayout {
  const { boxWidth, boxHeight, rowHeight } = sizes;
  /** How far apart two generations sit, on either side of the root. */
  const pitch = boxWidth + columnGap;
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
  const rowsOf = (slot: PedigreeSlotView): TreePersonView[] => (offersSiblings(slot, slots) ? siblings.get(slot.personId) : undefined) ?? [];
  // How far an ancestor's node reaches above and below its middle: half its height, and on the side of their siblings
  // the toggle, when they have one, and the rows.
  const reach = (datum: UpDatum, below: boolean): number => {
    if (datum.kind === 'add') {
      return rowHeight / 2;
    }
    const { slot } = datum;
    const rows = offersSiblings(slot, slots) && siblingsBelow(slot) === below ? siblingsHeight(rowsOf(slot).length, sizes) : 0;
    return boxHeight / 2 + rows;
  };
  // Separation is in pixels, as on the descendants' side, so an add button takes no more room than it needs and
  // sibling rows push only the neighbour on their side away. d3 passes neighbours in either order; depth-first order
  // puts the upper of two in one generation first.
  const upTree = hierarchy<UpDatum>({ kind: 'person', slot: rootSlot }, upChildren);
  const upOrder = new Map<HierarchyNode<UpDatum>, number>();
  upTree.eachBefore((node) => upOrder.set(node, upOrder.size));
  const up = tree<UpDatum>()
    .nodeSize([1, pitch])
    .separation((a, b) => {
      const [upper, lower] = upOrder.get(a)! < upOrder.get(b)! ? [a, b] : [b, a];
      return reach(upper.data, true) + reach(lower.data, false) + (a.parent === b.parent ? rowGap : 2 * rowGap);
    })(upTree);

  const descent = layBranch(descendants, sizes);

  const nodes: TreeNode[] = [];
  const bands: TreeBand[] = [];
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
    toggles: upToggles(rootSlot, slots, siblings, sizes).concat(downToggles(descent, sizes)),
    x: -boxWidth / 2,
    y: -boxHeight / 2,
    width: boxWidth,
    height: boxHeight,
  };
  nodes.push(root);

  // A person's sibling rows, by the person's slot, the oldest on top, with the toggle's place between them and the box.
  const rowsAt = new Map<number, PersonNode[]>();
  const placeRows = (box: PersonNode, slot: PedigreeSlotView): PersonNode[] => {
    const people = rowsOf(slot);
    const top = siblingsBelow(slot) ? box.y + boxHeight + siblingsHeight(0, sizes) + stackGap : box.y - siblingsHeight(people.length, sizes);
    const rows = people.map((person, i): PersonNode => ({
      kind: 'person',
      side: 'sibling',
      key: `sibling:${slot.number}:${person.personId}`,
      person,
      name: siblingName(person, slot),
      moreParents: 0,
      toggles: [],
      x: box.x,
      y: top + i * (rowHeight + stackGap),
      width: boxWidth,
      height: rowHeight,
    }));
    rowsAt.set(slot.number, rows);
    return rows;
  };
  nodes.push(...placeRows(root, rootSlot));

  const ancestors: TreeNode[] = [];
  const placedUp = new Map<HierarchyPointNode<UpDatum>, TreeNode>([[up, root]]);
  for (const node of up.descendants()) {
    if (node.depth === 0) {
      continue;
    }
    const datum = node.data;
    const left = node.depth * pitch - boxWidth / 2;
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
        toggles: upToggles(datum.slot, slots, siblings, sizes),
        x: left,
        y: centreY(node) - boxHeight / 2,
        width: boxWidth,
        height: boxHeight,
      });
      placeRows(ancestors[ancestors.length - 1] as PersonNode, datum.slot);
    } else {
      ancestors.push({
        kind: 'add',
        key: `add:${datum.action.slot}`,
        action: datum.action,
        toggles: [],
        x: left,
        y: centreY(node) - rowHeight / 2,
        width: boxWidth,
        height: rowHeight,
      });
    }
    placedUp.set(node, ancestors[ancestors.length - 1]);
  }
  // One line from each person to their parents, forking halfway across the gap. Parents through a possible match get a
  // dashed line of their own, and so does a missing parent's button: from the fork, or from the person when nothing else
  // is drawn from there, so no stretch is drawn twice. The person's sibling rows join their own upright, which reaches
  // the person's line and so the fork.
  for (const node of up.descendants()) {
    if (!node.children || node.data.kind !== 'person') {
      continue;
    }
    const from = edgeMiddle(placedUp.get(node)!, 'right');
    const spineX = from.x + columnGap / 2;
    const branchTo = (to: Point) => `M${spineX},${from.y}V${to.y}H${to.x}`;
    const parentBoxes = node.children.map((c) => placedUp.get(c)!).filter((box) => box.kind === 'person');
    const leftOf = (boxes: PersonNode[]) => boxes.map((box) => edgeMiddle(box, 'left'));
    const parents = leftOf(parentBoxes.filter((box) => !box.slot!.throughMatch));
    const possible = leftOf(parentBoxes.filter((box) => box.slot!.throughMatch));
    if (parentBoxes.length > 1) {
      bands.push(bandBehind(`band:up:${node.data.slot.number}`, parentBoxes[0], parentBoxes[1]));
    }
    if (parents.length > 0) {
      links.push({ key: `up:${node.data.slot.number}`, path: fork(spineX, [from, ...parents]) });
      const rows = (rowsAt.get(node.data.slot.number) ?? []).map((row) => edgeMiddle(row, 'right'));
      if (rows.length > 0) {
        const rowsX = from.x + siblingReach;
        links.push({ key: `siblings:${node.data.slot.number}`, path: fork(rowsX, [...rows, { x: rowsX, y: from.y }]) });
      }
    }
    if (possible.length > 0) {
      const path = parents.length > 0 ? possible.map(branchTo).join('') : fork(spineX, [from, ...possible]);
      links.push({ key: `through:${node.data.slot.number}`, path, possible: true });
    }
    for (const add of node.children) {
      if (add.data.kind !== 'add') {
        continue;
      }
      const to = edgeMiddle(placedUp.get(add)!, 'left');
      const path = parentBoxes.length > 0 ? branchTo(to) : fork(spineX, [from, to]);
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

  // Descendants, depth first, the root's box keeping its centre at 0. A person k generations down sits k pitches left
  // of the root, their partners under them. Gives the person's box, for their parents' line to join.
  const placeBranch = (
    { node, families }: Branch,
    middle: number,
    depth: number,
    path: string,
    under: { parent: TreePersonView; family: DescentFamilyView } | null,
  ): PersonNode => {
    const { person } = node;
    const left = -depth * pitch - boxWidth / 2;
    const spineX = left - toggleReach;
    let self = root;
    if (under) {
      self = {
        kind: 'person',
        side: 'down',
        key: `down:${path}`,
        person,
        name: descendantName(person, under.parent, under.family),
        moreParents: 0,
        toggles: downToggles({ node, families }, sizes),
        x: left,
        y: middle - boxHeight / 2,
        width: boxWidth,
        height: boxHeight,
      };
      nodes.push(self);
    }
    let last: Placed = self;
    families.forEach((placed, f) => {
      const { family } = placed;
      partnerSlot(family).forEach((partner, i) => {
        const place = {
          // On the line from the first of a family's other parents, when it has several.
          toggles: i === 0 && families.length > 1 ? familyToggles(node, placed, sizes) : [],
          x: left,
          y: middle + placed.partners[i] - boxHeight / 2,
          width: boxWidth,
          height: boxHeight,
        };
        const box: PersonNode | UnrecordedNode = partner
          ? {
              kind: 'person',
              side: 'partner',
              key: `partner:${path}.${f}.${i}`,
              person: partner,
              name: partnerName(partner, person, family),
              moreParents: 0,
              possible: !!family.throughMatch,
              ...place,
            }
          : { kind: 'unrecorded', key: `unrecorded:${path}.${f}`, ...place };
        nodes.push(box);
        last = box;
      });
    });
    if (last !== self) {
      bands.push(bandBehind(`band:${path}`, self, last));
    }
    // A closed toggle has no line through it on this side either.
    if (self.toggles.some((t) => t.direction === 'down' && !t.open)) {
      links.push({ key: `toggle:${self.key}:down`, path: `M${left},${middle}H${spineX}` });
    }
    families.forEach(({ family, joined, children }, f) => {
      const from = joined.map((y) => ({ x: left, y: middle + y }));
      const possible = !!family.throughMatch;
      if (children.length > 0) {
        const to = children.map(({ at, branch }, i) => edgeMiddle(placeBranch(branch, middle + at, depth + 1, `${path}.${f}.${i}`, { parent: person, family }), 'right'));
        links.push({ key: `family:${path}.${f}`, path: fork(spineX, [...from, ...to]), possible });
      } else if (family.closed) {
        // The same short line for a closed family, from the other parent, or joining them when it has more.
        links.push({ key: `closed:${path}.${f}`, path: from.length > 1 ? fork(spineX, from) : `M${left},${from[0].y}H${spineX}`, possible });
      }
    });
    return self;
  };
  placeBranch(descent, 0, 0, '0', null);

  // Move everything so the chart starts at the padding.
  const bounds = boundsOf([...nodes, ...nodes.flatMap(toggleAreas)])!;
  const minX = bounds.x - padding;
  const minY = bounds.y - padding;
  for (const placed of [...nodes, ...bands]) {
    placed.x -= minX;
    placed.y -= minY;
  }
  return {
    nodes,
    bands,
    links: links.map((l) => ({ ...l, path: shiftPath(l.path, -minX, -minY) })),
    width: bounds.width + 2 * padding,
    height: bounds.height + 2 * padding,
    root,
  };
}

/** A round toggle for the parents or the children, centred on a point from the left and the top of its box. */
function branchToggle(direction: 'up' | 'down', person: TreePersonView, open: boolean, centre: Point): BranchToggle {
  return { direction, person, open, x: centre.x - toggleSize / 2, y: centre.y - toggleSize / 2, width: toggleSize, height: toggleSize };
}

/**
 * The toggles of an ancestor or the root: one beside the box for those who have parents, which shows or hides them,
 * open once they are drawn, and one over or under it for those who offer siblings, open once their rows are drawn.
 */
function upToggles(
  slot: PedigreeSlotView,
  slots: ReadonlyMap<number, PedigreeSlotView>,
  siblings: ReadonlyMap<string, TreePersonView[]>,
  { boxWidth, boxHeight, rowHeight }: TreeSizes,
): Toggle[] {
  const open = slots.has(slot.number * 2) || slots.has(slot.number * 2 + 1);
  const toggles: Toggle[] = open || canExpandUp(slot) ? [branchToggle('up', slot, open, { x: boxWidth + toggleReach, y: boxHeight / 2 })] : [];
  if (offersSiblings(slot, slots)) {
    toggles.push({
      direction: 'siblings',
      person: slot,
      open: siblings.has(slot.personId),
      count: slot.siblings!,
      x: 0,
      y: siblingsBelow(slot) ? boxHeight + siblingsGap : -siblingsGap - rowHeight,
      width: boxWidth,
      height: rowHeight,
    });
  }
  return toggles;
}

/**
 * The toggle beside a descendant or the root who has children, which shows or hides them with the other parent: open
 * once their family is drawn, and then midway between the parents. Someone with several families has none once they are
 * drawn, as each has its own.
 */
function downToggles({ node, families }: Pick<Branch, 'node' | 'families'>, { boxHeight }: TreeSizes): Toggle[] {
  return node.childrenBeyond && families.length <= 1
    ? [branchToggle('down', node.person, families.length > 0, { x: -toggleReach, y: boxHeight / 2 + (families[0]?.middle ?? 0) })]
    : [];
}

/**
 * The toggle of one of a person's several families, which shows or hides its children alone. It is the first other
 * parent's, and level with them, or midway between them when there are more.
 */
function familyToggles(node: DescendantView, { family, partners, middle }: BranchFamily, { boxHeight }: TreeSizes): Toggle[] {
  if (family.children.length === 0 && !family.closed) {
    return [];
  }
  const toggle = branchToggle('down', node.person, !family.closed, { x: -toggleReach, y: boxHeight / 2 + middle - partners[0] });
  return [{ ...toggle, family: { key: familyKey(node.person, family), coParents: family.coParents, throughMatch: family.throughMatch } }];
}

/** Where a box's toggles stand, so the chart has room for the ones past its outermost boxes. */
function toggleAreas(node: TreeNode): Area[] {
  return node.toggles.map((t) => ({ x: node.x + t.x, y: node.y + t.y, width: t.width, height: t.height }));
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
