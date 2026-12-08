import { Signal, signal } from '@angular/core';
import { Observable, Subscription } from 'rxjs';
import { DescendantView, DescendantsView, PedigreeSlotView, PedigreeView } from '../core/models';

/** The generations the tree first reads above the root, the root counting as the first. */
export const rootAncestorGenerations = 4;
/** The generations it first reads below the root. */
export const rootDescendantGenerations = 1;
/** The generations an expansion reads above a person, the person counting as the first: parents and grandparents. */
export const ancestorStep = 3;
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

/** The query parameter for a list of person IDs, or null for none, which drops it from the URL. */
export function formatIds(ids: readonly string[]): string | null {
  return ids.length > 0 ? ids.join(',') : null;
}

/** Whether the slot's person offers to show more ancestors: they have parents not drawn, and are not too deep. */
export function canExpandUp(slot: PedigreeSlotView): boolean {
  return !!slot.parentsBeyond && generationOf(slot.number) <= lastExpandableGeneration;
}

/**
 * The root's ancestors as one chart: the root's own chart, with the chart of each expanded person grafted under every
 * slot where that person sits, and so on up. A grafted chart's root is the slot it is grafted at, so the slot keeps
 * what the root's chart said of it.
 */
export function graftAncestors(
  root: PedigreeView,
  charts: ReadonlyMap<string, PedigreeView>,
  expanded: ReadonlySet<string>,
): Map<number, PedigreeSlotView> {
  const slots = new Map(root.slots.map((s) => [s.number, s]));
  const queue = [...slots.values()];
  while (queue.length > 0) {
    const slot = queue.shift()!;
    const chart = charts.get(slot.personId);
    if (!canExpandUp(slot) || !expanded.has(slot.personId) || !chart) {
      continue;
    }
    for (const local of chart.slots) {
      if (local.number === 1) {
        continue;
      }
      const number = graftedNumber(slot.number, local.number);
      if (!slots.has(number)) {
        const grafted = { ...local, number };
        slots.set(number, grafted);
        queue.push(grafted);
      }
    }
  }
  return slots;
}

/**
 * Whether the charts read so far reach the parents of the person in `slot`. They do not at the last generation a chart
 * read: a parent added there comes back only as `parentsBeyond`, so it is drawn once that person's ancestors are opened.
 */
export function parentsRead(
  slot: number,
  slots: ReadonlyMap<number, PedigreeSlotView>,
  charts: ReadonlyMap<string, PedigreeView>,
  expanded: ReadonlySet<string>,
): boolean {
  const generation = generationOf(slot);
  if (generation < rootAncestorGenerations) {
    return true;
  }
  // A chart grafted at an anchor on the slot's line reads from the anchor's generation through ancestorStep of them.
  for (let anchor = slot; anchor >= 1; anchor = Math.floor(anchor / 2)) {
    const person = slots.get(anchor);
    const grafted = !!person && canExpandUp(person) && expanded.has(person.personId) && charts.has(person.personId);
    if (grafted && generation < generationOf(anchor) + ancestorStep - 1) {
      return true;
    }
  }
  return false;
}

/**
 * The root's descendants as one tree: below each expanded person who has children not read, the families their own
 * chart read, and so on down. A grafted person keeps `childrenBeyond`, so a branch reads as open when it has families.
 */
export function graftDescendants(
  root: DescendantView,
  charts: ReadonlyMap<string, DescendantsView>,
  expanded: ReadonlySet<string>,
): DescendantView {
  const graft = (node: DescendantView, depth: number): DescendantView => {
    // A cycle in bad data could graft forever; no real family is this deep.
    if (depth > 200) {
      return node;
    }
    const chart = node.childrenBeyond && expanded.has(node.person.personId) ? charts.get(node.person.personId) : undefined;
    const families = chart ? chart.root.families : node.families;
    return { ...node, families: families.map((f) => ({ ...f, children: f.children.map((c) => graft(c, depth + 1)) })) };
  };
  return graft(root, 0);
}

export type Direction = 'up' | 'down';

/** How the chart store names one expansion: `up:<id>` or `down:<id>`. */
export function expansionKey(direction: Direction, personId: string): string {
  return `${direction}:${personId}`;
}

/**
 * The charts read for expanded people, in each direction, kept for the life of the page so a branch closed and opened
 * again does not read again. `want` fetches what the expanded people need and is not loaded or loading yet.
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
   * Reads the charts of the expanded people again after an edit that may change them, keeping each one drawn until its
   * new chart arrives. Charts of people no longer expanded are dropped, so they are read afresh when opened.
   */
  refresh(up: readonly string[], down: readonly string[]): void {
    this.cancel();
    this.failedKeys.set(new Set());
    this.upCharts.update((charts) => new Map([...charts].filter(([id]) => up.includes(id))));
    this.downCharts.update((charts) => new Map([...charts].filter(([id]) => down.includes(id))));
    for (const id of up) {
      this.fetch('up', id, true);
    }
    for (const id of down) {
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
