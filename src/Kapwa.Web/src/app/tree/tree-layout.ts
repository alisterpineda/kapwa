import { HierarchyPointNode, hierarchy, tree } from 'd3-hierarchy';
import { DescendantView, DescentFamilyView, PedigreeSlotView, TreePersonView } from '../core/models';
import type { Area } from './pan-zoom';
import { canExpandUp } from './tree-data';
import { AddAction, addActionsFor, ancestorName, descendantName, partnerName, partnerRelation } from './tree-lines';

/** The sizes the layout places in, in CSS pixels before zoom. */
export const boxWidth = 256;
export const boxHeight = 80;
/** The button in a missing parent's place, a short one at the start of the column. */
export const addWidth = 144;
export const addHeight = 32;
/** A partner's box, and the dashed box of an other parent not recorded, stacked under a descendant or the root. */
export const partnerHeight = 64;
/** The space between the boxes of one person's stack. */
const stackGap = 8;
/** The space between siblings, doubled between cousins, on both sides of the root. */
const rowGap = 16;
const columnGap = 48;
const padding = 32;

/** The key of the root's or an ancestor's box, by their slot. */
export function ancestorKey(slot: number): string {
  return slot === 1 ? 'root' : `up:${slot}`;
}

/** How far apart two generations sit, on either side of the root. */
const ancestorPitch = boxWidth + columnGap;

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

/** A person's box. `slot` is set for the root and ancestors; `relation` for a partner. */
export interface PersonNode extends Placed {
  kind: 'person';
  side: 'root' | 'up' | 'down' | 'partner';
  person: TreePersonView;
  slot?: PedigreeSlotView;
  /** The box's accessible name. */
  name: string;
  moreParents: number;
  toggles: Toggle[];
  /** A partner's tie to the person above them: "Spouse of Antonio Alagon" or "Co-parent with Antonio Alagon". */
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
   * Every node in reading order: the root, the ancestors by slot, then the root's partners and the descendants depth
   * first, each person followed by their partners.
   */
  nodes: TreeNode[];
  /** The connectors, as SVG path data; `missing` for one to a missing parent's place. */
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

/** The height an ancestor's node takes in its column. */
function upHeight(datum: UpDatum): number {
  return datum.kind === 'person' ? boxHeight : addHeight;
}
/** A descendant and the stack of partners under them; `family` is the index of their parent's family they belong to. */
type DownDatum = { node: DescendantView; parent: TreePersonView | null; path: string; family: number };

/** A link from the right middle of one node to the left middle of another, bending halfway across the gap. */
function elbow(fromX: number, fromY: number, toX: number, toY: number): string {
  const middle = (fromX + toX) / 2;
  return `M${fromX},${fromY}H${middle}V${toY}H${toX}`;
}

/** The boxes in a family's slot under the person: one per co-parent, or one dashed box (`null`) when none is recorded. */
function partnerSlot(family: DescentFamilyView): (TreePersonView | null)[] {
  return family.coParents.length > 0 ? family.coParents : [null];
}

/** How many boxes stand under a person, across all their families' slots. */
function partnerCount(node: DescendantView): number {
  return node.families.reduce((count, family) => count + partnerSlot(family).length, 0);
}

/** The height of a person's stack: their box with their partners' boxes under it. */
function stackHeight(node: DescendantView): number {
  return boxHeight + partnerCount(node) * (partnerHeight + stackGap);
}

/**
 * Places the root's ancestors to its right, each father above his child's mother, and its descendants to its left,
 * one generation per column on both sides. Under the root and each descendant stand their partners, one box per
 * family's other parent (a dashed one where it is not recorded), and each family's children hang from that box, and
 * from the person's too when they have only the one family, as a child's line forks to both parents. Both
 * sides are laid out as tidy trees, so a branch opened deep on one side does not spread the rest of the tree apart.
 * With `canAdd`, each end of line on the ancestors' side has a button to add a parent there.
 */
export function layoutTree(slots: ReadonlyMap<number, PedigreeSlotView>, descendants: DescendantView, canAdd: boolean): TreeLayout {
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
  // Separation is in pixels, as on the descendants' side, so an add button takes no more room than it needs.
  const up = tree<UpDatum>()
    .nodeSize([1, ancestorPitch])
    .separation((a, b) => (upHeight(a.data) + upHeight(b.data)) / 2 + (a.parent === b.parent ? rowGap : 2 * rowGap))(
      hierarchy<UpDatum>({ kind: 'person', slot: rootSlot }, upChildren),
    );

  // Descendants: one hierarchy node per person's whole stack, its children every family's children in family order.
  // Separation is in pixels, so neighbouring stacks of any height stay apart.
  const downChildren = (datum: DownDatum): DownDatum[] =>
    datum.node.families.flatMap((family, f) =>
      family.children.map((node, i) => ({ node, parent: datum.node.person, path: `${datum.path}.${f}.${i}`, family: f })),
    );
  const down = tree<DownDatum>()
    .nodeSize([1, ancestorPitch])
    .separation((a, b) => (stackHeight(a.data.node) + stackHeight(b.data.node)) / 2 + (a.parent === b.parent ? rowGap : 2 * rowGap))(
      hierarchy<DownDatum>({ node: descendants, parent: null, path: '0', family: 0 }, downChildren),
    );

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
        key: ancestorKey(datum.slot.number),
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
        width: addWidth,
        height: addHeight,
      });
      links.push({ key: `add:${datum.action.slot}`, path: elbow(childRight, centreY(childNode), left, centreY(node)), missing: true });
    }
  }
  const slotOf = (node: TreeNode) => (node.kind === 'person' ? node.slot!.number : node.kind === 'add' ? node.action.slot : 0);
  nodes.push(...ancestors.sort((a, b) => slotOf(a) - slotOf(b)));

  // Descendants, depth first. d3 places each stack's centre at `x`; everything moves so the root's box, the top of its
  // own stack, keeps its centre at 0. A person k generations down sits k pitches left of the root, their partners
  // under them.
  const shiftDown = -boxHeight / 2 - (down.x - stackHeight(descendants) / 2);
  const stackTop = (node: HierarchyPointNode<DownDatum>) => node.x - stackHeight(node.data.node) / 2 + shiftDown;
  /**
   * The boxes each family's children are joined to, by family: the family's boxes under the person, with the person's
   * own box first when they have only the one family. With more, a line to the person would merge every family's
   * children into one.
   */
  const joinedOf = new Map<HierarchyPointNode<DownDatum>, Placed[][]>();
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
      const joined = joinedOf.get(node.parent!)![datum.family];
      joined.forEach((box, i) =>
        links.push({
          key: joined.length === 1 ? `down:${datum.path}` : `down:${datum.path}:${i}`,
          path: elbow(left + boxWidth, top + boxHeight / 2, box.x, box.y + box.height / 2),
        }),
      );
    }
    let y = top + boxHeight + stackGap;
    const slots: Placed[][] = datum.node.families.map((family, f) => {
      const marriage = family.kind === 'marriage';
      const relation = partnerRelation(person, marriage);
      return partnerSlot(family).map((partner, i) => {
        const place = { x: left, y, width: boxWidth, height: partnerHeight };
        const box: PersonNode | UnrecordedNode = partner
          ? {
              kind: 'person',
              side: 'partner',
              key: `partner:${datum.path}.${f}.${i}`,
              person: partner,
              name: partnerName(partner, person, marriage),
              moreParents: 0,
              toggles: [],
              relation,
              ...place,
            }
          : { kind: 'unrecorded', key: `unrecorded:${datum.path}.${f}`, ...place };
        y += partnerHeight + stackGap;
        nodes.push(box);
        return box;
      });
    });
    joinedOf.set(node, slots.length === 1 ? [[self, ...slots[0]]] : slots);
  });

  // Move everything so the chart starts at the padding.
  const bounds = boundsOf(nodes)!;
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
