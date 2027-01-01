import { Signal, WritableSignal, signal } from '@angular/core';
import { Observable, Subscription } from 'rxjs';
import { DescendantView, DescendantsView, DescentFamilyView, PedigreeSlotView, PedigreeView, TreePersonView, TreeSiblingsView } from '../core/models';

/**
 * The generations the tree first reads above the root, the root counting as the first: the root, their parents and
 * their grandparents, which is what the first draw shows.
 */
export const rootAncestorGenerations = 3;
/** The generations it first reads below the root: their children. */
export const rootDescendantGenerations = 1;
/** The generations an expansion reads above a person, the person counting as the first: their parents. */
export const ancestorStep = 2;
/** The generations an expansion reads below a person: their children. */
export const descendantStep = 1;
/**
 * The deepest generation, counting the root as the first, whose people may be expanded further. Slot numbers past it
 * would no longer be exact in JavaScript.
 */
export const lastExpandableGeneration = 50;

/**
 * The generation of an ahnentafel slot, counting the root as the first: the number of binary digits in the slot. This
 * is exact for every safe integer, where `Math.log2` rounds up just below a large power of two.
 */
export function generationOf(slot: number): number {
  return slot.toString(2).length;
}

/**
 * Where slot `local` of a chart rooted at the person in slot `anchor` lands in the root's chart: the local chart's
 * generation g below its root keeps its position among that generation's slots, under the anchor.
 */
export function graftedNumber(anchor: number, local: number): number {
  const depth = generationOf(local) - 1;
  const first = 2 ** depth;
  return anchor * first + (local - first);
}

/** The person IDs, or family keys, in a query parameter, in order, each once. */
export function parseIds(param: string | null | undefined): string[] {
  return [...new Set((param ?? '').split(',').map((id) => id.trim()).filter((id) => id.length > 0))];
}

/** The query parameter for a list of person IDs or family keys. An empty list is an empty parameter, which says that nothing is open. */
export function formatIds(ids: readonly string[]): string {
  return ids.join(',');
}

/** The people whose parents the first draw shows: the root and their parents, so the grandparents end each line. */
export function firstOpenUp(root: PedigreeView): string[] {
  return [...new Set(root.slots.filter((s) => s.number <= 3).sort((a, b) => a.number - b.number).map((s) => s.personId))];
}

/** The people whose children the first draw shows: the root. */
export function firstOpenDown(root: DescendantsView): string[] {
  return [root.rootPersonId];
}

/** Whether the slot's person offers to show more ancestors: they have parents not drawn, and are not too deep. */
export function canExpandUp(slot: PedigreeSlotView): boolean {
  return !!slot.parentsBeyond && generationOf(slot.number) <= lastExpandableGeneration;
}

/**
 * The root's ancestors as one chart, as far as the open people show them: a person's parents are drawn only when the
 * person is open, and so on up, so closing someone hides every ancestor above them and opening them again brings back
 * whoever is still open there. Where an open person ends what a chart read, their own chart is grafted under every slot
 * where they sit. A person whose parents are known and not drawn has `parentsBeyond` set, like one at the end of a read.
 * A person also drawn between their slot and the root is marked `repeated` there and goes no further, so a line that
 * loops ends.
 */
export function graftAncestors(
  root: PedigreeView,
  charts: ReadonlyMap<string, PedigreeView>,
  open: ReadonlySet<string>,
): Map<number, PedigreeSlotView> {
  const known = new Map(root.slots.map((s) => [s.number, s]));
  const drawn = new Map<number, PedigreeSlotView>();
  const rootSlot = known.get(1);
  const queue = rootSlot ? [rootSlot] : [];
  while (queue.length > 0) {
    const slot = queue.shift()!;
    if (isRepeated(slot, drawn)) {
      drawn.set(slot.number, { ...slot, parentsBeyond: false, repeated: true });
      continue;
    }
    const father = slot.number * 2;
    const chart = charts.get(slot.personId);
    if (open.has(slot.personId) && canExpandUp(slot) && chart && !known.has(father) && !known.has(father + 1)) {
      for (const local of chart.slots) {
        const number = graftedNumber(slot.number, local.number);
        if (local.number !== 1 && !known.has(number)) {
          known.set(number, { ...local, number });
        }
      }
    }
    const parents = [known.get(father), known.get(father + 1)].filter((p) => p !== undefined);
    if (parents.length === 0) {
      drawn.set(slot.number, slot);
    } else if (open.has(slot.personId)) {
      drawn.set(slot.number, { ...slot, parentsBeyond: false });
      queue.push(...parents);
    } else {
      drawn.set(slot.number, { ...slot, parentsBeyond: true });
    }
  }
  return drawn;
}

/** Whether the slot's person is also in a slot below it, on the way down to the root. */
function isRepeated(slot: PedigreeSlotView, below: ReadonlyMap<number, PedigreeSlotView>): boolean {
  for (let number = Math.floor(slot.number / 2); number >= 1; number = Math.floor(number / 2)) {
    if (below.get(number)?.personId === slot.personId) {
      return true;
    }
  }
  return false;
}

/**
 * The open people whose own chart has to be read, given each place a person holds in the charts read so far and
 * whether that place ends its read with more beyond: everyone but those some chart already read past, or found to
 * have no more. Someone no chart holds is read too, so a line open several generations out arrives in one round of
 * reads.
 */
function toRead(open: readonly string[], places: Iterable<readonly [personId: string, end: boolean]>): string[] {
  const ends = new Map<string, boolean>();
  for (const [id, end] of places) {
    ends.set(id, (ends.get(id) ?? true) && end);
  }
  return open.filter((id) => ends.get(id) ?? true);
}

/** The open people whose own chart has to be read to draw their parents, as `toRead` works them out. */
export function ancestorsToRead(root: PedigreeView, charts: ReadonlyMap<string, PedigreeView>, open: readonly string[]): string[] {
  const places = [root, ...charts.values()].flatMap((chart) => {
    const numbers = new Set(chart.slots.map((s) => s.number));
    return chart.slots.map((s) => [s.personId, !!s.parentsBeyond && !numbers.has(s.number * 2) && !numbers.has(s.number * 2 + 1)] as const);
  });
  return toRead(open, places);
}

/**
 * How the URL names one of a person's families, among those with children: the person's ID and those of the other
 * parents, joined by dots, or the person's alone when no other parent is recorded. A family through a possible match
 * starts with the ID of the person whose it is. Each of the two has one such family for each set of other parents.
 */
export function familyKey(person: TreePersonView, family: DescentFamilyView): string {
  return [family.throughMatch ?? person, ...family.coParents].map((p) => p.personId).join('.');
}

/** Whether a read went below the person, or they are known to have children it did not read. */
function hasChildren(node: DescendantView): boolean {
  return node.childrenBeyond || node.families.some((f) => f.children.length > 0);
}

/**
 * The root's descendants as one tree, as far as the open people show them: a person's families are drawn only when the
 * person is open, from the read that went below them or else from their own chart, and so on down. Everyone with
 * children has `childrenBeyond` set, so a branch reads as open when it has families and as closed when it has none. A
 * person with no children keeps the families read for them, as they have no branch to close. Of a person with several
 * families, those named in `closed` are drawn without their children and marked so; the one family of anyone else opens
 * and closes with the person. A person also drawn
 * between their box and the root has no families and no `childrenBeyond` there, so a line that loops ends.
 */
export function graftDescendants(
  root: DescendantView,
  charts: ReadonlyMap<string, DescendantsView>,
  open: ReadonlySet<string>,
  closed: ReadonlySet<string> = new Set(),
): DescendantView {
  const graft = (node: DescendantView, above: ReadonlySet<string>): DescendantView => {
    // Someone who is their own ancestor is drawn once more and no further, or the line would never end.
    if (above.has(node.person.personId)) {
      return { ...node, families: [], childrenBeyond: false };
    }
    if (!hasChildren(node)) {
      return node;
    }
    const families = node.families.length > 0 ? node.families : charts.get(node.person.personId)?.root.families;
    if (!families || !open.has(node.person.personId)) {
      return { ...node, families: [], childrenBeyond: true };
    }
    const line = new Set(above).add(node.person.personId);
    return {
      ...node,
      childrenBeyond: true,
      families: families.map((f) =>
        families.length > 1 && f.children.length > 0 && closed.has(familyKey(node.person, f))
          ? { ...f, children: [], closed: true }
          : { ...f, children: f.children.map((c) => graft(c, line)) },
      ),
    };
  };
  return graft(root, new Set());
}

/** The open people whose own chart has to be read to draw their children, as `toRead` works them out. */
export function descendantsToRead(root: DescendantView, charts: ReadonlyMap<string, DescendantsView>, open: readonly string[]): string[] {
  const places: [string, boolean][] = [];
  const visit = (node: DescendantView, depth: number): void => {
    places.push([node.person.personId, node.childrenBeyond && node.families.length === 0]);
    // A cycle in bad data could walk forever; no real family is this deep.
    if (depth < 200) {
      node.families.forEach((f) => f.children.forEach((c) => visit(c, depth + 1)));
    }
  };
  for (const chart of [root, ...[...charts.values()].map((c) => c.root)]) {
    visit(chart, 0);
  }
  return toRead(open, places);
}

/**
 * Whether the slot's person offers their siblings: they have some, and a parent of theirs is drawn, since the siblings
 * hang from the line that joins the person to their parents.
 */
export function offersSiblings(slot: PedigreeSlotView, slots: ReadonlyMap<number, PedigreeSlotView>): boolean {
  return (slot.siblings ?? 0) > 0 && (slots.has(slot.number * 2) || slots.has(slot.number * 2 + 1));
}

/** The open people whose siblings have to be read: those among the drawn slots who offer them. */
export function siblingsToRead(slots: ReadonlyMap<number, PedigreeSlotView>, open: ReadonlySet<string>): string[] {
  return [...new Set([...slots.values()].filter((s) => open.has(s.personId) && offersSiblings(s, slots)).map((s) => s.personId))];
}

/**
 * The sibling rows to draw, by person: for each open person among the drawn slots who offers siblings and whose
 * siblings have been read, the others among the read's children, in birth order.
 */
export function treeSiblingRows(
  slots: ReadonlyMap<number, PedigreeSlotView>,
  charts: ReadonlyMap<string, TreeSiblingsView>,
  open: ReadonlySet<string>,
): Map<string, TreePersonView[]> {
  const rows = new Map<string, TreePersonView[]>();
  for (const id of siblingsToRead(slots, open)) {
    const chart = charts.get(id);
    if (!chart) {
      continue;
    }
    const others = chart.children.filter((c) => c.personId !== id);
    if (others.length > 0) {
      rows.set(id, others);
    }
  }
  return rows;
}

/** What a toggle shows or hides of a person: their parents, their children or their siblings. */
export type Direction = 'up' | 'down' | 'siblings';

/** How the chart store names one expansion: `up:<id>`, `down:<id>` or `siblings:<id>`. */
export function expansionKey(direction: Direction, personId: string): string {
  return `${direction}:${personId}`;
}

/**
 * The charts read for open people, in each direction, kept for the life of the page so a branch closed and opened
 * again does not read again. `want` fetches what the open people need and is not loaded or loading yet.
 */
export class TreeCharts {
  private readonly upCharts = signal<ReadonlyMap<string, PedigreeView>>(new Map());
  private readonly downCharts = signal<ReadonlyMap<string, DescendantsView>>(new Map());
  private readonly siblingCharts = signal<ReadonlyMap<string, TreeSiblingsView>>(new Map());
  private readonly failedKeys = signal<ReadonlySet<string>>(new Set());
  private readonly pendingKeys = signal<ReadonlySet<string>>(new Set());
  private readonly requests = new Map<string, Subscription>();

  readonly ancestors: Signal<ReadonlyMap<string, PedigreeView>> = this.upCharts.asReadonly();
  readonly descendants: Signal<ReadonlyMap<string, DescendantsView>> = this.downCharts.asReadonly();
  readonly siblings: Signal<ReadonlyMap<string, TreeSiblingsView>> = this.siblingCharts.asReadonly();
  /** The expansions that could not be read, by `expansionKey`. */
  readonly failed: Signal<ReadonlySet<string>> = this.failedKeys.asReadonly();
  /** The expansions being read, by `expansionKey`. */
  readonly pending: Signal<ReadonlySet<string>> = this.pendingKeys.asReadonly();

  constructor(
    private readonly fetchUp: (personId: string) => Observable<PedigreeView>,
    private readonly fetchDown: (personId: string) => Observable<DescendantsView>,
    private readonly fetchSiblings: (personId: string) => Observable<TreeSiblingsView>,
  ) {}

  /** Whether the expansion of the person in this direction could not be read. */
  hasFailed(direction: Direction, personId: string): boolean {
    return this.failedKeys().has(expansionKey(direction, personId));
  }

  /** Reads the chart of each expanded person not read, being read or failed yet. */
  want(up: readonly string[], down: readonly string[], siblings: readonly string[]): void {
    for (const id of up) {
      this.fetch('up', id);
    }
    for (const id of down) {
      this.fetch('down', id);
    }
    for (const id of siblings) {
      this.fetch('siblings', id);
    }
  }

  /** Reads one expansion again after it failed. */
  retry(direction: Direction, personId: string): void {
    const key = expansionKey(direction, personId);
    this.failedKeys.update((failed) => {
      const next = new Set(failed);
      next.delete(key);
      return next;
    });
    this.fetch(direction, personId);
  }

  /** Forgets every chart and failure, so `want` reads them again. */
  clear(): void {
    this.cancel();
    this.upCharts.set(new Map());
    this.downCharts.set(new Map());
    this.siblingCharts.set(new Map());
    this.failedKeys.set(new Set());
  }

  /**
   * Reads again, after an edit that may change them, the charts held for the people still open, keeping each one drawn
   * until its new chart arrives. Charts of people no longer open are dropped, so they are read afresh when opened.
   */
  refresh(up: readonly string[], down: readonly string[], siblings: readonly string[]): void {
    this.cancel();
    this.failedKeys.set(new Set());
    this.upCharts.update((charts) => new Map([...charts].filter(([id]) => up.includes(id))));
    this.downCharts.update((charts) => new Map([...charts].filter(([id]) => down.includes(id))));
    this.siblingCharts.update((charts) => new Map([...charts].filter(([id]) => siblings.includes(id))));
    for (const id of this.upCharts().keys()) {
      this.fetch('up', id, true);
    }
    for (const id of this.downCharts().keys()) {
      this.fetch('down', id, true);
    }
    for (const id of this.siblingCharts().keys()) {
      this.fetch('siblings', id, true);
    }
  }

  private cancel(): void {
    for (const request of this.requests.values()) {
      request.unsubscribe();
    }
    this.requests.clear();
    this.pendingKeys.set(new Set());
  }

  private fetch(direction: Direction, personId: string, again = false): void {
    switch (direction) {
      case 'up':
        return this.read(direction, personId, this.upCharts, this.fetchUp, again);
      case 'down':
        return this.read(direction, personId, this.downCharts, this.fetchDown, again);
      case 'siblings':
        return this.read(direction, personId, this.siblingCharts, this.fetchSiblings, again);
    }
  }

  private read<T>(
    direction: Direction,
    personId: string,
    charts: WritableSignal<ReadonlyMap<string, T>>,
    fetch: (personId: string) => Observable<T>,
    again: boolean,
  ): void {
    const key = expansionKey(direction, personId);
    if ((!again && charts().has(personId)) || this.pendingKeys().has(key) || this.failedKeys().has(key)) {
      return;
    }
    this.pendingKeys.update((pending) => new Set(pending).add(key));
    const settle = () => {
      this.requests.delete(key);
      this.pendingKeys.update((pending) => {
        const next = new Set(pending);
        next.delete(key);
        return next;
      });
    };
    const request = fetch(personId).subscribe({
      next: (chart) => {
        settle();
        charts.update((held) => new Map(held).set(personId, chart));
      },
      error: () => {
        settle();
        this.failedKeys.update((failed) => new Set(failed).add(key));
      },
    });
    if (!request.closed) {
      this.requests.set(key, request);
    }
  }
}
