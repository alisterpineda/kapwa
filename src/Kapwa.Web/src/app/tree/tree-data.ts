import { Signal, signal } from '@angular/core';
import { Observable, Subscription } from 'rxjs';
import { DescendantView, DescendantsView, PedigreeSlotView, PedigreeView } from '../core/models';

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

/** The person IDs in a query parameter, in order, each once. */
export function parseIds(param: string | null | undefined): string[] {
  return [...new Set((param ?? '').split(',').map((id) => id.trim()).filter((id) => id.length > 0))];
}

/** The query parameter for a list of person IDs. An empty list is an empty parameter, which says that nothing is open. */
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

/** Whether a read went below the person, or they are known to have children it did not read. */
function hasChildren(node: DescendantView): boolean {
  return node.childrenBeyond || node.families.some((f) => f.children.length > 0);
}

/**
 * The root's descendants as one tree, as far as the open people show them: a person's families are drawn only when the
 * person is open, from the read that went below them or else from their own chart, and so on down. Everyone with
 * children has `childrenBeyond` set, so a branch reads as open when it has families and as closed when it has none. A
 * person with no children keeps the families read for them, as they have no branch to close.
 */
export function graftDescendants(
  root: DescendantView,
  charts: ReadonlyMap<string, DescendantsView>,
  open: ReadonlySet<string>,
): DescendantView {
  const graft = (node: DescendantView, depth: number): DescendantView => {
    // A cycle in bad data could graft forever; no real family is this deep.
    if (depth > 200 || !hasChildren(node)) {
      return node;
    }
    const families = node.families.length > 0 ? node.families : charts.get(node.person.personId)?.root.families;
    if (!families || !open.has(node.person.personId)) {
      return { ...node, families: [], childrenBeyond: true };
    }
    return {
      ...node,
      childrenBeyond: true,
      families: families.map((f) => ({ ...f, children: f.children.map((c) => graft(c, depth + 1)) })),
    };
  };
  return graft(root, 0);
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

export type Direction = 'up' | 'down';

/** How the chart store names one expansion: `up:<id>` or `down:<id>`. */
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
  private readonly failedKeys = signal<ReadonlySet<string>>(new Set());
  private readonly pendingKeys = signal<ReadonlySet<string>>(new Set());
  private readonly requests = new Map<string, Subscription>();

  readonly ancestors: Signal<ReadonlyMap<string, PedigreeView>> = this.upCharts.asReadonly();
  readonly descendants: Signal<ReadonlyMap<string, DescendantsView>> = this.downCharts.asReadonly();
  /** The expansions that could not be read, by `expansionKey`. */
  readonly failed: Signal<ReadonlySet<string>> = this.failedKeys.asReadonly();
  /** The expansions being read, by `expansionKey`. */
  readonly pending: Signal<ReadonlySet<string>> = this.pendingKeys.asReadonly();

  constructor(
    private readonly fetchUp: (personId: string) => Observable<PedigreeView>,
    private readonly fetchDown: (personId: string) => Observable<DescendantsView>,
  ) {}

  /** Whether the expansion of the person in this direction could not be read. */
  hasFailed(direction: Direction, personId: string): boolean {
    return this.failedKeys().has(expansionKey(direction, personId));
  }

  /** Reads the chart of each expanded person not read, being read or failed yet. */
  want(up: readonly string[], down: readonly string[]): void {
    for (const id of up) {
      this.fetch('up', id);
    }
    for (const id of down) {
      this.fetch('down', id);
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
    this.failedKeys.set(new Set());
  }

  /**
   * Reads again, after an edit that may change them, the charts held for the people still open, keeping each one drawn
   * until its new chart arrives. Charts of people no longer open are dropped, so they are read afresh when opened.
   */
  refresh(up: readonly string[], down: readonly string[]): void {
    this.cancel();
    this.failedKeys.set(new Set());
    this.upCharts.update((charts) => new Map([...charts].filter(([id]) => up.includes(id))));
    this.downCharts.update((charts) => new Map([...charts].filter(([id]) => down.includes(id))));
    for (const id of this.upCharts().keys()) {
      this.fetch('up', id, true);
    }
    for (const id of this.downCharts().keys()) {
      this.fetch('down', id, true);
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
    const key = expansionKey(direction, personId);
    const loaded = !again && (direction === 'up' ? this.upCharts().has(personId) : this.downCharts().has(personId));
    if (loaded || this.pendingKeys().has(key) || this.failedKeys().has(key)) {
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
    const fail = () => {
      settle();
      this.failedKeys.update((failed) => new Set(failed).add(key));
    };
    const request =
      direction === 'up'
        ? this.fetchUp(personId).subscribe({
            next: (chart) => {
              settle();
              this.upCharts.update((charts) => new Map(charts).set(personId, chart));
            },
            error: fail,
          })
        : this.fetchDown(personId).subscribe({
            next: (chart) => {
              settle();
              this.downCharts.update((charts) => new Map(charts).set(personId, chart));
            },
            error: fail,
          });
    if (!request.closed) {
      this.requests.set(key, request);
    }
  }
}
