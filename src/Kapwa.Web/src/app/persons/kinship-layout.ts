import { joinedList, kinWord } from '../core/labels';
import { KinshipConnectionView, KinshipLinkView, KinshipView, TreePersonView } from '../core/models';
import { shiftPath } from '../tree/shift-path';
import { PathMark, coupleMarks, coupleWord, isDashed, kinLine, linkOf, nameIn, personIn } from './kinship-lines';
import { capitalized, relatedName } from './person-lines';

/** A person's box, in CSS pixels from the chart's top left corner. `ways` are the connections they are on, by place in the answer. */
export interface ChartBox {
  person: TreePersonView;
  x: number;
  y: number;
  ways: number[];
  /** Whose child or partner they are on the chart, for a screen reader, which the lines tell nothing. */
  tie: string | null;
}

/** The soft tint behind a couple, or behind someone and their several partners. */
export interface ChartBand {
  key: string;
  x: number;
  y: number;
  width: number;
  height: number;
  ways: number[];
}

/** A stretch of line, as SVG path data. `dashed` marks a non-birth or challenged tie or one by a possible match, and `challenged` a disputed one. */
export interface ChartLine {
  key: string;
  path: string;
  dashed: boolean;
  challenged: boolean;
}

/** What there is to know about a link or a couple, centred on `x` with its first line at `y`. */
export interface ChartNote {
  key: string;
  x: number;
  y: number;
  marks: PathMark[];
  ways: number[];
}

export interface KinshipChart {
  width: number;
  height: number;
  boxWidth: number;
  boxHeight: number;
  boxes: ChartBox[];
  bands: ChartBand[];
  lines: ChartLine[];
  notes: ChartNote[];
  /** The lines of each connection alone, by its place in the answer, to pick it out over the rest. */
  routes: ChartLine[][];
}

const widestBox = 240;
const narrowestBox = 152;
/** The width from which a box has room for a photo. */
export const photoFrom = 184;
/** The space between any two boxes of a row, siblings and partners alike. */
const boxGap = 28;
/** The space between a box and a line that passes it on its way to a row further down. */
const passGap = 18;
/** The space between the boxes of a row and the first and last bar in the gap under or over it. */
const barReach = 22;
/** The least space between two upright lines side by side. */
const lineGap = 12;
/** The space between two bars of one gap, and between the lines two families start with under one parent. */
const barGap = 14;
export const noteHeight = 24;

/** The most a note can take beside boxes of this width, past which its text is cut short. */
export function widestNote(boxWidth: number): number {
  return boxWidth + 2 * boxGap;
}
const bandReach = 6;
/** How many children who lead to nobody else on the chart stand in one row; more branch to either side of one line. */
const mostInRow = 2;
const armLength = 24;
const armGap = 14;

/** The child of a family, and what links them to the parents on the chart. */
interface Child {
  id: string;
  links: KinshipLinkView[];
}

interface Couple {
  /** The two of them; `selfId` is whichever of the two compared is one, if any. */
  partnerId: string;
  selfId: string;
  relation: 'spouse' | 'partner';
  ended: boolean;
  /** Whether they are the two compared. */
  betweenCompared: boolean;
  /** The connections they are on as a couple. */
  ways: Set<number>;
}

interface Family {
  key: string;
  parents: string[];
  children: Child[];
}

/** Where a run of line leaves the row above or enters the row below, and how to shift it a little. */
interface RunEnd {
  x: () => number;
  move: (by: number) => void;
}

/** The lines that one bar joins, in the gap under a row: down from `tops` to the bar, and from it to `bottoms`. */
interface Run {
  key: string;
  row: number;
  tops: RunEnd[];
  bottoms: RunEnd[];
}

/** Something that takes room in a row: people side by side, a line passing through, or children on branches. */
interface Unit {
  members: string[];
  width: number;
  /** The middle, from left to right. */
  x: number;
}

/** What stands under what: every one of `ups`, in the row `row`, is joined to every one of `downs`, in the row below. */
interface Join {
  row: number;
  ups: string[];
  downs: string[];
}

/** Who stands where in each row, unit by unit. */
type Order = string[][][];

/** Finds the order with the fewest crossed lines, which holds for boxes of any width. It is the slow part, so it is done once for an answer. */
export function planChart(view: KinshipView): Order {
  return place(view, widestBox).order;
}

/**
 * Every way two people are related as one chart: each person once, a generation to a row, with the lines of the Tree
 * view, which join only parents and children. Couples stand side by side on a band, and so do the parents of one child,
 * without one when they are not recorded as a couple. The boxes narrow so that the chart fits `available`, down to a width where it no longer does.
 */
export function layChart(view: KinshipView, available: number, order: Order = planChart(view)): KinshipChart {
  let { chart } = place(view, widestBox, order);
  for (let width = widestBox - 8; chart.width > available && width >= narrowestBox; width -= 8) {
    ({ chart } = place(view, width, order));
  }
  return chart;
}

/** The height that holds everyone's name, what they are and their years, by a guess at how many lines each takes. */
function heightFor(view: KinshipView, boxWidth: number): number {
  const room = boxWidth - (boxWidth < photoFrom ? 28 : 70);
  const lines = (text: string | null, letter: number) => (text ? Math.min(2, Math.ceil((text.length * letter) / room)) : 0);
  const heights = view.people.map((person) => {
    const { kin, years } = kinLine(view, person);
    return lines(relatedName(person), 7.6) * 20 + (lines(kin, 6.4) + (years ? 1 : 0)) * 16;
  });
  return Math.max(48, ...heights) + 16;
}

/** Lays the chart out with boxes of this width, in the order given or, without one, the best found. */
function place(view: KinshipView, boxWidth: number, known?: Order): { chart: KinshipChart; order: Order } {
  const { children, couples, waysOf, seen } = gather(view);
  const boxHeight = heightFor(view, boxWidth);
  const byId = new Map(view.people.map((p) => [p.personId, p]));
  const families = familiesOf(children);
  const branching = branchingFamilies(view, families, couples);
  const branchIds = new Set(branching.flatMap((f) => f.children.map((c) => c.id)));
  const rows = rowsOf(seen, families, couples);

  // Children on branches take one place in their row, as `branches:<family>`.
  const standIn = (family: Family) => (branching.includes(family) ? [`branches:${family.key}`] : family.children.map((c) => c.id));
  const blockWidth = 2 * (boxWidth + armLength);
  const widthOf = (id: string) => (id.startsWith('branches:') ? blockWidth : id.startsWith('pass:') ? 0 : boxWidth);

  // A line to someone further down than the next row passes through the rows between, which leave it room.
  const joins: Join[] = [];
  const passes = new Map<string, string[]>();
  const rowOf = new Map([...rows].filter(([id]) => !branchIds.has(id)));
  // A parent's line passes through rows too, when the other parent stands lower.
  const feet = new Map<string, string[]>();
  const feetOf = (family: Family, parentId: string) => feet.get(`${family.key}:${parentId}`) ?? [];
  for (const family of families) {
    const from = Math.max(...family.parents.map((p) => rows.get(p)!));
    for (const parent of family.parents) {
      const row = rows.get(parent)!;
      const down = Array.from({ length: from - row }, (_, i) => `pass:${parent}:to:${family.key}:${row + 1 + i}`);
      down.forEach((foot, i) => rowOf.set(foot, row + 1 + i));
      feet.set(`${family.key}:${parent}`, down);
      down.forEach((foot, i) => joins.push({ row: row + i, ups: [down[i - 1] ?? parent], downs: [foot] }));
    }
    const downs = standIn(family).map((id) => {
      const row = rows.get(branching.includes(family) ? family.children[0].id : id)!;
      rowOf.set(id, row);
      const through = Array.from({ length: Math.max(0, row - from - 1) }, (_, i) => `pass:${id}:${from + 1 + i}`);
      through.forEach((pass, i) => rowOf.set(pass, from + 1 + i));
      passes.set(id, through);
      [...through, id].slice(1).forEach((to, i) => joins.push({ row: from + 1 + i, ups: [through[i]], downs: [to] }));
      return through[0] ?? id;
    });
    joins.push({ row: from, ups: family.parents.map((p) => feetOf(family, p).at(-1) ?? p), downs });
  }

  const besides = families.filter((family) => family.parents.every((p) => feetOf(family, p).length === 0));
  const units = unitsOf(rowOf, besides, couples, sideOf(view), widthOf);
  const { middle, order } = arrange(units, joins, boxWidth, [view.personId, view.otherPersonId], childless(view, families, couples), known);

  // From top to bottom: the room each gap needs for its bars and notes, then where each row starts.
  const notesOf = new Map(children.map((c) => [c.id, linkOf(view, c.links).marks]));
  const lastRow = Math.max(...rowOf.values());
  const centred = ports(families, middle);
  const nudged = new Map<string, number>();
  const portOf = (family: Family, parentId: string) => centred(family, parentId) + (nudged.get(`${family.key}:${parentId}`) ?? 0);
  const port = (family: Family, parentId: string): RunEnd => ({
    x: () => portOf(family, parentId),
    move: (by) => nudged.set(`${family.key}:${parentId}`, (nudged.get(`${family.key}:${parentId}`) ?? 0) + by),
  });
  const pass = (id: string): RunEnd => ({ x: () => middle.get(id)!, move: (by) => middle.set(id, middle.get(id)! + by) });
  /** Where the line from a parent meets the bar of the family. */
  const endOf = (family: Family, parentId: string) => middle.get(feetOf(family, parentId).at(-1) ?? '') ?? portOf(family, parentId);
  const routed = families.map((family) => ({ family, row: rowOf.get(feetOf(family, family.parents[0]).at(-1) ?? family.parents[0])! }));
  const bars = layBars([
    ...routed.map(({ family, row }): Run => ({
      key: `family:${family.key}`,
      row,
      tops: family.parents.map((p) => (feetOf(family, p).length > 0 ? pass(feetOf(family, p).at(-1)!) : port(family, p))),
      bottoms: standIn(family).map((id) => pass(passes.get(id)![0] ?? id)),
    })),
    ...families.flatMap((family) =>
      family.parents.flatMap((p) =>
        feetOf(family, p).map((foot, i, down): Run => ({ key: foot, row: rowOf.get(foot)! - 1, tops: [i === 0 ? port(family, p) : pass(down[i - 1])], bottoms: [pass(foot)] })),
      ),
    ),
    ...[...passes].flatMap(([id, through]) =>
      [...through, id].slice(1).map((to, i): Run => ({ key: to, row: rowOf.get(through[i])!, tops: [pass(through[i])], bottoms: [pass(to)] })),
    ),
  ]);

  // A couple on two rows, as when one descends from the other, has no band to write on: one of them says it.
  const together = (couple: Couple) => units.some((row) => row.some(({ members }) => members.includes(couple.selfId) && members.includes(couple.partnerId)));
  const coupleNotes = couples
    .filter(together)
    .map((couple) => ({ couple, marks: coupleMarks(couple) }))
    .filter(({ marks }) => marks.length > 0);
  const apart = couples
    .filter((couple) => !together(couple))
    .map((couple) => {
      const text = `${capitalized(coupleWord(couple, byId.get(couple.selfId)!))} of ${nameIn(view, couple.partnerId)}`;
      return { couple, marks: [{ kind: 'type' as const, text }, ...coupleMarks(couple, true)] };
    });
  const marksOver = (id: string) => (notesOf.get(id)?.length ?? 0) + apart.filter(({ couple }) => couple.selfId === id).reduce((sum, { marks }) => sum + marks.length, 0);
  const tops: number[] = [];
  const raised: number[] = [];
  const gapTops: number[] = [];
  let y = 0;
  const branchLayouts = new Map(branching.map((family) => [family.key, layBranches(family, notesOf, boxHeight)]));
  for (let row = 0; row <= lastRow; row++) {
    const inRow = [...rowOf].filter(([, r]) => r === row).map(([id]) => id);
    const notes = Math.max(0, ...inRow.map(marksOver));
    // A couple's notes stand on the edge of their band, and those of the links above them.
    raised[row] = Math.max(0, ...coupleNotes.filter(({ couple }) => rowOf.get(couple.selfId) === row).map(({ marks }) => marks.length));
    y += (notes + raised[row]) * noteHeight - (notes === 0 && raised[row] > 0 ? noteHeight / 2 : 0);
    tops[row] = y;
    y += Math.max(boxHeight, ...inRow.filter((id) => id.startsWith('branches:')).map((id) => branchLayouts.get(id.slice('branches:'.length))!.height));
    gapTops[row] = y;
    y += 2 * barReach + (bars.deepest.get(row) ?? 0) * barGap;
  }
  const height = gapTops[lastRow];
  const barY = (row: number, key: string) => gapTops[row] + barReach + bars.of.get(key)! * barGap;

  const boxes: ChartBox[] = [];
  const notes: ChartNote[] = [];
  const lines: ChartLine[] = [];
  const ways = (id: string) => [...(waysOf.get(id) ?? [])];
  const putBox = (id: string, x: number, top: number) =>
    boxes.push({ person: byId.get(id)!, x: x - boxWidth / 2, y: top, ways: ways(id), tie: tieOf(id, view, children, couples) });

  for (const [id, row] of rowOf) {
    if (byId.has(id)) {
      putBox(id, middle.get(id)!, tops[row]);
      const marks = notesOf.get(id) ?? [];
      if (marks.length > 0) {
        notes.push({ key: `link:${id}`, x: middle.get(id)!, y: tops[row] - (marks.length + raised[row]) * noteHeight - 6, marks, ways: ways(id) });
      }
    }
  }

  // The lines of each family: down from the parents to one bar, and from it to each child.
  const isChallenged = (l: KinshipLinkView) => l.status === 'challenged';
  const drops = new Map<string, { from: (parentId: string) => string; bar: number; start: number; down: string }>();
  for (const { family, row } of routed) {
    const at = barY(row, `family:${family.key}`);
    const from = (parentId: string) => {
      const start = `M${portOf(family, parentId)},${tops[rowOf.get(parentId)!] + boxHeight}`;
      return feetOf(family, parentId).reduce((path, foot) => `${path}V${barY(rowOf.get(foot)! - 1, foot)}H${middle.get(foot)}`, start) + `V${at}`;
    };
    const starts: number[] = [];
    for (const id of standIn(family)) {
      const through = passes.get(id)!;
      const start = middle.get(through[0] ?? id)!;
      starts.push(start);
      const down = [...through, id].slice(1).reduce((path, to, i) => {
        const x = middle.get(to)!;
        return x === middle.get(through[i]) ? path : `${path}V${barY(rowOf.get(through[i])!, to)}H${x}`;
      }, `M${start},${at}`);
      const branches = branchLayouts.get(family.key);
      if (branches) {
        const x = middle.get(id)!;
        const top = tops[rowOf.get(id)!];
        const allLinks = family.children.flatMap((c) => c.links);
        lines.push({
          key: `spine:${family.key}`,
          path: `${down}V${top + branches.arms.at(-1)!.y}`,
          dashed: allLinks.every(isDashed),
          challenged: allLinks.every(isChallenged),
        });
        for (const { child, side, y: armY } of branches.arms) {
          const arm = top + armY;
          const boxX = x + side * (armLength + boxWidth / 2);
          putBox(child.id, boxX, arm - boxHeight / 2);
          const marks = notesOf.get(child.id)!;
          if (marks.length > 0) {
            notes.push({ key: `link:${child.id}`, x: boxX, y: arm + boxHeight / 2 + 3, marks, ways: ways(child.id) });
          }
          lines.push({
            key: `down:${child.id}`,
            path: `M${x},${arm}H${x + side * armLength}`,
            dashed: child.links.some(isDashed),
            challenged: child.links.some(isChallenged),
          });
          drops.set(child.id, { from, bar: at, start, down: `${down}V${arm}H${x + side * armLength}` });
        }
      } else {
        const childLinks = family.children.find((c) => c.id === id)!.links;
        const whole = `${down}V${tops[rowOf.get(id)!]}`;
        lines.push({ key: `down:${id}`, path: whole, dashed: childLinks.some(isDashed), challenged: childLinks.some(isChallenged) });
        drops.set(id, { from, bar: at, start, down: whole });
      }
    }
    // A child's own line is dashed or challenged when any of their links is, and one that serves several when each of them is.
    const links = family.children.flatMap((c) => c.links);
    for (const parent of family.parents) {
      lines.push({
        key: `up:${family.key}:${parent}`,
        path: from(parent),
        dashed: links.every((l) => l.parentPersonId !== parent || isDashed(l)),
        challenged: links.every((l) => l.parentPersonId !== parent || isChallenged(l)),
      });
    }
    const xs = [...family.parents.map((p) => endOf(family, p)), ...starts];
    if (Math.max(...xs) > Math.min(...xs)) {
      lines.push({
        key: `bar:${family.key}`,
        path: `M${Math.min(...xs)},${at}H${Math.max(...xs)}`,
        dashed: links.every(isDashed),
        challenged: links.every(isChallenged),
      });
    }
  }

  const routes = view.connections.map((connection, way) =>
    stepsOf(connection).flatMap((step): ChartLine[] => {
      const drop = drops.get(step.personId)!;
      const parents = step.links.map((l) => l.parentPersonId);
      const family = families.find((f) => f.children.some((c) => c.id === step.personId))!;
      const xs = [...parents.map((p) => endOf(family, p)), drop.start];
      const key = `${way}:${step.personId}`;
      const across = {
        key: `${key}:bar`,
        path: `M${Math.min(...xs)},${drop.bar}H${Math.max(...xs)}`,
        dashed: step.links.every(isDashed),
        challenged: step.links.every(isChallenged),
      };
      return [
        ...step.links.map((l) => ({ key: `${key}:${l.relationshipId}`, path: drop.from(l.parentPersonId), dashed: isDashed(l), challenged: isChallenged(l) })),
        ...(Math.max(...xs) > Math.min(...xs) ? [across] : []),
        { key, path: drop.down, dashed: step.links.some(isDashed), challenged: step.links.some(isChallenged) },
      ];
    }),
  );

  const bands = bandsOf(units, couples, rowOf, tops, middle, { boxWidth, boxHeight });
  for (const { couple, marks } of coupleNotes) {
    const x = (middle.get(couple.partnerId)! + middle.get(couple.selfId)!) / 2;
    notes.push({ key: `couple:${couple.selfId}+${couple.partnerId}`, x, y: tops[rowOf.get(couple.selfId)!] - bandReach + noteHeight / 2 - marks.length * noteHeight, marks, ways: [...couple.ways] });
  }

  const written = new Map<string, number>();
  for (const { couple, marks } of apart) {
    const { selfId, partnerId } = couple;
    const row = rowOf.get(selfId)!;
    const under = (written.get(selfId) ?? notesOf.get(selfId)?.length ?? 0) + marks.length;
    written.set(selfId, under);
    notes.push({ key: `couple:${selfId}+${partnerId}`, x: middle.get(selfId)!, y: tops[row] - (under + raised[row]) * noteHeight - 6, marks, ways: [...couple.ways] });
  }

  return { chart: framed({ height, boxWidth, boxHeight, boxes, bands, lines, notes, routes }), order };
}

const stepsOf = ({ toPerson, toOther, couple }: KinshipConnectionView) => [...toPerson, ...toOther, ...(couple?.children ?? [])];

/** Everyone the connections name, each once in the order met, with the links to their parents and the couples among them. */
function gather(view: KinshipView): { children: Child[]; couples: Couple[]; waysOf: Map<string, Set<number>>; seen: string[] } {
  const children = new Map<string, Map<string, KinshipLinkView>>();
  const waysOf = new Map<string, Set<number>>();
  const meet = (id: string, way: number) => waysOf.set(id, (waysOf.get(id) ?? new Set()).add(way));

  view.connections.forEach((connection, way) => {
    connection.ancestorIds.forEach((id) => meet(id, way));
    for (const { personId, links } of stepsOf(connection)) {
      const known = children.get(personId) ?? new Map<string, KinshipLinkView>();
      links.forEach((link) => {
        // By the parent too, as one relationship may be drawn to either person of a possible match on different ways.
        known.set(`${link.relationshipId}:${link.parentPersonId}`, link);
        meet(link.parentPersonId, way);
      });
      children.set(personId, known);
      meet(personId, way);
    }
    const { couple } = connection;
    if (couple) {
      const selfId = couple.side === 'person' ? view.personId : view.otherPersonId;
      meet(couple.partnerPersonId, way);
      meet(selfId, way);
    }
  });

  const compared = [view.personId, view.otherPersonId];
  const couples = view.couples.map(({ personId, partnerPersonId, relation, ended }): Couple => {
    const [selfId, partnerId] = compared.includes(personId) ? [personId, partnerPersonId] : [partnerPersonId, personId];
    const together = [...waysOf.get(selfId)!].filter((way) => waysOf.get(partnerId)!.has(way));
    // The two compared are on every way, but as a couple only on the one that says so.
    const betweenCompared = compared.includes(selfId) && compared.includes(partnerId);
    const ways = betweenCompared
      ? together.filter((way) => {
          const { couple } = view.connections[way];
          return couple?.children.length === 0 && compared.includes(couple.partnerPersonId);
        })
      : together;
    return { partnerId, selfId, relation, ended, betweenCompared, ways: new Set(ways) };
  });
  return {
    children: [...children].map(([id, links]) => ({ id, links: [...links.values()] })),
    couples,
    waysOf,
    seen: [...waysOf.keys()],
  };
}

/** The children by the parents they have on the chart, so that those with the same ones share a line. */
function familiesOf(children: Child[]): Family[] {
  const families = new Map<string, Family>();
  for (const child of children) {
    const parents = [...new Set(child.links.map((l) => l.parentPersonId))];
    const key = [...parents].sort().join('+');
    const family = families.get(key) ?? { key, parents, children: [] };
    family.children.push(child);
    families.set(key, family);
  }
  return [...families.values()];
}

/** The children of each family who lead to nobody else on the chart. */
function childless(view: KinshipView, families: Family[], couples: Couple[]): string[][] {
  const busy = new Set([view.personId, view.otherPersonId, ...families.flatMap((f) => f.parents), ...couples.flatMap((c) => [c.partnerId, c.selfId])]);
  return families.map((f) => f.children.map((c) => c.id).filter((id) => !busy.has(id)));
}

/** The families whose children are too many for a row, and lead to nobody else on the chart. */
function branchingFamilies(view: KinshipView, families: Family[], couples: Couple[]): Family[] {
  const leaves = childless(view, families, couples);
  return families.filter((f, i) => f.children.length > mostInRow && leaves[i].length === f.children.length);
}

/**
 * The row of each person: under all their parents, and level with their partners and with the other parents of their
 * children. Those who cannot be level, as when someone married their own descendant, are left where their parents put
 * them, and everyone else is still level.
 */
function rowsOf(ids: string[], families: Family[], couples: Couple[]): Map<string, number> {
  // Of couples who cannot all be level, the two compared come first.
  const pairs = [...couples].sort((a, b) => Number(b.betweenCompared) - Number(a.betweenCompared)).map((c) => [c.partnerId, c.selfId]);
  const parents = families.map((f) => f.parents).filter((p) => p.length > 1);
  const settle = (level: string[][]): { rows: Map<string, number>; settled: boolean } => {
    const rows = new Map(ids.map((id) => [id, 0]));
    const lower = (id: string, row: number): boolean => rows.get(id)! < row && !!rows.set(id, row);
    for (let pass = 0; pass <= 2 * ids.length; pass++) {
      let moved = false;
      for (const family of families) {
        const under = Math.max(...family.parents.map((p) => rows.get(p)!)) + 1;
        family.children.forEach((c) => (moved = lower(c.id, under) || moved));
      }
      for (const group of level) {
        const row = Math.max(...group.map((id) => rows.get(id)!));
        group.forEach((id) => (moved = lower(id, row) || moved));
      }
      if (!moved) {
        return { rows, settled: true };
      }
    }
    return { rows, settled: false };
  };

  if (settle([]).settled) {
    const level: string[][] = [];
    for (const group of [...pairs, ...parents]) {
      if (settle([...level, group]).settled) {
        level.push(group);
      }
    }
    return closeUp(settle(level).rows, families, level);
  }
  // A loop: each set of siblings one row under whoever comes before them, which at least draws everyone.
  const rows = new Map<string, number>();
  let next = 0;
  for (const id of ids) {
    if (!rows.has(id)) {
      const siblings = families.find((f) => f.children.some((c) => c.id === id))?.children.map((c) => c.id) ?? [id];
      siblings.forEach((sibling) => rows.set(sibling, next));
      next++;
    }
  }
  return rows;
}

/**
 * Brings everyone who stands higher than they must down to just above their nearest child, and those with no child on
 * the chart down to their nearest sibling. A longer line beside theirs, or a partner from one, can have left them behind.
 */
function closeUp(rows: Map<string, number>, families: Family[], level: string[][]): Map<string, number> {
  const groupOf = new Map([...rows.keys()].map((id) => [id, [id]]));
  for (const ids of level) {
    const group = [...new Set(ids.flatMap((id) => groupOf.get(id)!))];
    group.forEach((id) => groupOf.set(id, group));
  }
  const groups = [...new Set(groupOf.values())];
  /** The lowest row the group can stand in, or null when nobody says. */
  const lowest = (group: string[]): number | null => {
    const below = families.filter((f) => f.parents.some((p) => group.includes(p))).flatMap((f) => f.children.map((c) => rows.get(c.id)! - 1));
    const beside = families.flatMap((f) => (f.children.some((c) => group.includes(c.id)) ? f.children.filter((c) => !group.includes(c.id)).map((c) => rows.get(c.id)!) : []));
    const limits = below.length > 0 ? below : beside;
    return limits.length > 0 ? Math.min(...limits) : null;
  };
  // Each move is a row or more down and none goes past the last row, so this ends.
  for (let moved = true; moved; ) {
    moved = false;
    for (const group of groups) {
      const row = lowest(group);
      if (row !== null && row > rows.get(group[0])!) {
        group.forEach((id) => rows.set(id, row));
        moved = true;
      }
    }
  }
  const first = Math.min(...rows.values());
  return new Map([...rows].map(([id, row]) => [id, row - first]));
}

/** Which side each person belongs on: below 0 with the first person, above 0 with the other, 0 for whom they share. */
function sideOf(view: KinshipView): (id: string) => number {
  const sides = new Map<string, number>();
  const lean = (id: string, by: number) => sides.set(id, (sides.get(id) ?? 0) + by);
  for (const { toPerson, toOther } of view.connections) {
    toPerson.forEach((s) => lean(s.personId, -1));
    toOther.forEach((s) => lean(s.personId, 1));
  }
  lean(view.personId, -0.5);
  lean(view.otherPersonId, 0.5);
  return (id) => sides.get(id) ?? 0;
}

/** The units of each row, partners and the parents of each of `families` in one unit, from left to right by the side they belong on. */
function unitsOf(
  rowOf: Map<string, number>,
  families: Family[],
  couples: Couple[],
  side: (id: string) => number,
  widthOf: (id: string) => number,
): Unit[][] {
  const unitOf = new Map([...rowOf.keys()].map((id) => [id, [id]]));
  const join = (a: string, b: string) => {
    let left = unitOf.get(a)!;
    let right = unitOf.get(b)!;
    if (left === right || rowOf.get(a) !== rowOf.get(b)) {
      return;
    }
    // Each stands at the end that meets the other, as far as those already beside them allow.
    left = left.at(-1) === a ? left : [...left].reverse();
    right = right[0] === b ? right : [...right].reverse();
    const joined = [...left, ...right];
    joined.forEach((id) => unitOf.set(id, joined));
  };
  for (const { partnerId, selfId } of couples) {
    // The one of the two compared stands on their own side.
    if (side(selfId) < 0) {
      join(selfId, partnerId);
    } else {
      join(partnerId, selfId);
    }
  }
  for (const family of families) {
    const parents = [...family.parents].sort((a, b) => side(a) - side(b));
    parents.slice(1).forEach((parent, i) => join(parents[i], parent));
  }

  const rows = Array.from({ length: Math.max(...rowOf.values()) + 1 }, () => [] as Unit[]);
  for (const members of new Set(unitOf.values())) {
    const width = members.reduce((sum, id) => sum + widthOf(id), 0) + (members.length - 1) * boxGap;
    rows[rowOf.get(members[0])!].push({ members, width, x: 0 });
  }
  const lean = (unit: Unit) => mean(unit.members.map((id) => (id.startsWith('pass:') ? side(id.split(':')[1]) : side(id))));
  rows.forEach((row) => row.sort((a, b) => lean(a) - lean(b)));
  return rows;
}

/**
 * Puts the units of each row in the order known, or else the one with the fewest crossed lines it finds, and then where
 * the lines run straightest. Returns the middle of each member, from left to right.
 */
function arrange(rows: Unit[][], joins: Join[], boxWidth: number, compared: [string, string], siblings: string[][], known?: Order): { middle: Map<string, number>; order: Order } {
  const middle = new Map<string, number>();
  const put = (unit: Unit) => {
    let left = unit.x - unit.width / 2;
    const each = (unit.width - (unit.members.length - 1) * boxGap) / unit.members.length;
    for (const id of unit.members) {
      middle.set(id, left + each / 2);
      left += each + boxGap;
    }
  };
  const pack = (row: Unit[]) => {
    row.forEach((unit, i) => (unit.x = i === 0 ? 0 : row[i - 1].x + apart(row[i - 1], unit)));
    const centre = (row[0].x - row[0].width / 2 + row.at(-1)!.x + row.at(-1)!.width / 2) / 2;
    row.forEach((unit) => (unit.x -= centre));
    row.forEach(put);
  };
  const orderNow = (): Order => rows.map((row) => row.map((unit) => [...unit.members]));
  const take = (order: Order) =>
    rows.forEach((row, r) => {
      const unitOf = new Map(row.flatMap((unit) => unit.members.map((id) => [id, unit])));
      row.splice(0, row.length, ...order[r].map((members) => Object.assign(unitOf.get(members[0])!, { members: [...members] })));
      pack(row);
    });
  rows.forEach(pack);
  const order = known ?? bestOrder(rows, joins, middle, compared, siblings, { put, pack, take, orderNow });
  take(order);

  straighten(rows, joins, middle, put);

  // Whole pixels. The sliver added rounds two middles that differ by a hair, as in a straight line, the same way.
  const from = Math.min(...rows.flat().map((unit) => unit.x - unit.width / 2));
  const settled = new Map([...middle].map(([id, x]) => [id, Math.round(x - from + 0.01) + boxWidth]));
  // A line that passes a row goes straight on when it is all but in line with where it goes next.
  for (const { ups, downs } of [...joins].sort((a, b) => b.row - a.row)) {
    if (ups.length === 1 && downs.length === 1 && ups[0].startsWith('pass:') && Math.abs(settled.get(ups[0])! - settled.get(downs[0])!) <= 4) {
      settled.set(ups[0], settled.get(downs[0])!);
    }
  }
  return { middle: settled, order };
}

/** How much it matters that a line from one to one other is straight, that a fork is centred, and that neighbours are close. */
const singlePull = 4;
const forkPull = 0.4;
const closePull = 0.5;

/** How many orders to start the search from: the first is by the sides people belong on, the rest are shuffled. */
const starts = 60;

/** The order of the units in each row, and of the people in each unit, with the fewest crossed lines found. */
function bestOrder(
  rows: Unit[][],
  joins: Join[],
  middle: Map<string, number>,
  [person, other]: [string, string],
  siblings: string[][],
  { put, pack, take, orderNow }: { put: (unit: Unit) => void; pack: (row: Unit[]) => void; take: (order: Order) => void; orderNow: () => Order },
): Order {
  const upsOf = new Map<string, string[]>();
  const downsOf = new Map<string, string[]>();
  for (const { ups, downs } of joins) {
    downs.forEach((id) => upsOf.set(id, [...(upsOf.get(id) ?? []), ...ups]));
    ups.forEach((id) => downsOf.set(id, [...(downsOf.get(id) ?? []), ...downs]));
  }
  /** Sorts each row by where the people it is joined to stand in the row before. */
  const sweep = (toward: Map<string, string[]>, from: Unit[][]) => {
    for (const row of from) {
      const wanted = new Map(
        row.map((unit) => {
          const pulls = unit.members.flatMap((id) => (toward.has(id) ? [mean(toward.get(id)!.map((other) => middle.get(other)!))] : []));
          if (pulls.length > 1 && pulls[0] > pulls.at(-1)!) {
            unit.members.reverse();
          }
          return [unit, pulls.length > 0 ? mean(pulls) : unit.x];
        }),
      );
      row.sort((a, b) => wanted.get(a)! - wanted.get(b)!);
      pack(row);
    }
  };

  const first = orderNow();
  let best = { order: first, crossed: crossings(joins, middle) };
  const random = randomFrom(1);
  for (let start = 0; start < starts && best.crossed > 0; start++) {
    take(start === 0 ? first : first.map((row) => shuffled(row, random).map((members) => (random() < 0.5 ? members : [...members].reverse()))));
    for (let i = 0; i < 6; i++) {
      if (i % 2 === 0) {
        sweep(upsOf, rows);
      } else {
        sweep(downsOf, [...rows].reverse());
      }
      const crossed = crossings(joins, middle);
      if (crossed < best.crossed) {
        best = { order: orderNow(), crossed };
      }
    }
  }

  // Of orders as good, the one with the first person to the left, and each couple the way round they began.
  take(best.order);
  if (middle.get(person)! > middle.get(other)!) {
    take(best.order.map((row) => row.map((members) => [...members].reverse()).reverse()));
  }
  const began = new Set(first.flat().map((members) => members.join()));
  for (const row of rows) {
    for (const unit of row) {
      if (!began.has(unit.members.join())) {
        unit.members.reverse();
        put(unit);
        if (crossings(joins, middle) > best.crossed) {
          unit.members.reverse();
          put(unit);
        }
      }
    }
  }
  // Children who lead to nobody else trade places freely, so they stand in the order they came in, the eldest first.
  for (const ids of siblings) {
    for (const row of rows) {
      const places = row.flatMap((unit, at) => (unit.members.length === 1 && ids.includes(unit.members[0]) ? [at] : []));
      const units = places.map((at) => row[at]).sort((a, b) => ids.indexOf(a.members[0]) - ids.indexOf(b.members[0]));
      places.forEach((at, i) => (row[at] = units[i]));
    }
  }
  return orderNow();
}

/** Numbers from 0 to 1 that look random and come out the same every time, so that a chart always draws alike. */
function randomFrom(seed: number): () => number {
  let state = seed;
  return () => {
    state = (state * 48271) % 2147483647;
    return state / 2147483647;
  };
}

function shuffled<T>(items: readonly T[], random: () => number): T[] {
  return items.map((item) => ({ item, at: random() })).sort((a, b) => a.at - b.at).map(({ item }) => item);
}

/** How far apart the middles of two units side by side are at least. */
function apart(left: Unit, right: Unit): number {
  return (left.width + right.width) / 2 + (left.width === 0 || right.width === 0 ? passGap : boxGap);
}

/**
 * Moves the units, in their order and with room between them, to where the lines run straightest: where the middle of
 * what stands over each join is nearest to the middle of what stands under it, and neighbours are not far apart. Each
 * round takes a step that cannot make the whole worse, so the units settle and never drift. A line that cannot be straight weighs less the further
 * out it is, which leaves a few with one clear bend and the rest straight.
 */
function straighten(rows: Unit[][], joins: Join[], middle: Map<string, number>, put: (unit: Unit) => void): void {
  const unitOf = new Map(rows.flat().flatMap((unit) => unit.members.map((id) => [id, unit])));
  const at = (ids: string[]) => mean(ids.map((id) => middle.get(id)!));
  const straight = joins.map(({ ups, downs }) => {
    const shares = new Map<Unit, number>();
    ups.forEach((id) => shares.set(unitOf.get(id)!, (shares.get(unitOf.get(id)!) ?? 0) + 1 / ups.length));
    downs.forEach((id) => shares.set(unitOf.get(id)!, (shares.get(unitOf.get(id)!) ?? 0) - 1 / downs.length));
    const base = ups.length === 1 && downs.length === 1 ? singlePull : forkPull;
    return { off: () => at(ups) - at(downs), shares: [...shares], base };
  });
  const close = rows.flatMap((row) =>
    row.slice(1).map((right, i) => ({
      off: () => right.x - row[i].x - apart(row[i], right),
      shares: [[right, 1], [row[i], -1]] as [Unit, number][],
      base: closePull,
    })),
  );
  const pulls = [...straight, ...close].map((pull) => ({ ...pull, total: pull.shares.reduce((sum, [, share]) => sum + Math.abs(share), 0), weight: 1 }));

  for (let round = 0; round < 6; round++) {
    pulls.forEach((pull) => (pull.weight = round === 0 ? pull.base : pull.base / Math.max(1, Math.abs(pull.off()))));
    for (let step = 0; step < 150; step++) {
      const slope = new Map<Unit, number>();
      const stiffness = new Map<Unit, number>();
      for (const pull of pulls) {
        const by = pull.weight * pull.off();
        for (const [unit, share] of pull.shares) {
          slope.set(unit, (slope.get(unit) ?? 0) + by * share);
          stiffness.set(unit, (stiffness.get(unit) ?? 0) + pull.weight * Math.abs(share) * pull.total);
        }
      }
      for (const row of rows) {
        const firm = row.map((unit) => stiffness.get(unit) || 1e-6);
        spread(row, row.map((unit, i) => unit.x - (slope.get(unit) ?? 0) / firm[i]), firm);
        row.forEach(put);
      }
    }
  }
}

/** Moves units as near as can be to where each is wanted, the firmer ones nearest, in their order and with room between them. */
function spread(row: Unit[], wanted: number[], firm: number[]): void {
  const offsets = [0];
  for (let i = 1; i < row.length; i++) {
    offsets.push(offsets[i - 1] + apart(row[i - 1], row[i]));
  }
  // With the room taken out, what is left is to keep the places in order: those out of order meet at their mean.
  const blocks: { sum: number; weight: number; count: number }[] = [];
  for (let i = 0; i < row.length; i++) {
    let block = { sum: (wanted[i] - offsets[i]) * firm[i], weight: firm[i], count: 1 };
    while (blocks.length > 0 && blocks.at(-1)!.sum / blocks.at(-1)!.weight > block.sum / block.weight) {
      const last = blocks.pop()!;
      block = { sum: last.sum + block.sum, weight: last.weight + block.weight, count: last.count + block.count };
    }
    blocks.push(block);
  }
  let i = 0;
  for (const { sum, weight, count } of blocks) {
    for (let n = 0; n < count; n++, i++) {
      row[i].x = sum / weight + offsets[i];
    }
  }
}

/** How many pairs of lines from different families cross. */
function crossings(joins: Join[], middle: Map<string, number>): number {
  const at = joins.map(({ row, ups, downs }) => ({ row, ups: ups.map((id) => middle.get(id)!), downs: downs.map((id) => middle.get(id)!) }));
  let crossed = 0;
  for (let a = 0; a < at.length; a++) {
    for (let b = a + 1; b < at.length; b++) {
      if (at[a].row !== at[b].row) {
        continue;
      }
      for (const up of at[a].ups) {
        for (const otherUp of at[b].ups) {
          for (const down of at[a].downs) {
            for (const otherDown of at[b].downs) {
              crossed += (up - otherUp) * (down - otherDown) < 0 ? 1 : 0;
            }
          }
        }
      }
    }
  }
  return crossed;
}

/**
 * Gives each run its bar in the gap, 0 for the highest, so that no two lines run on or along each other and are taken
 * for one: bars that overlap are on different heights, and a line that comes down where another goes on down ends on a
 * higher bar than the other starts from. Where two lines swap places neither height does, so one starts a little aside.
 */
function layBars(runs: Run[]): { of: Map<string, number>; deepest: Map<number, number> } {
  const of = new Map(runs.map((run) => [run.key, 0]));
  const deepest = new Map<number, number>();
  // From the bottom up, as moving where a line leaves a row moves where it entered that row.
  for (const row of [...new Set(runs.map((run) => run.row))].sort((a, b) => b - a)) {
    const spanOf = (run: Run) => {
      const xs = [...run.tops, ...run.bottoms].map((end) => end.x());
      return { left: Math.min(...xs), right: Math.max(...xs) };
    };
    const inRow = runs.filter((run) => run.row === row);
    const bent = () => inRow.filter((run) => spanOf(run).right - spanOf(run).left >= 1);
    const clash = (upper: Run, lower: Run) => (upper === lower ? undefined : upper.tops.find((top) => lower.bottoms.some((end) => Math.abs(end.x() - top.x()) < lineGap)));

    let waiting = bent();
    let placed: Run[] = [];
    for (let nudges = 0; waiting.length > 0; ) {
      const next = waiting.find((run) => !waiting.some((other) => clash(other, run)));
      if (next || nudges >= 4 * inRow.length) {
        const run = next ?? waiting[0];
        const { left, right } = spanOf(run);
        const above = placed.filter((other) => clash(other, run)).map((other) => of.get(other.key)! + 1);
        let bar = Math.max(0, ...above);
        while (placed.some((other) => of.get(other.key) === bar && spanOf(other).left <= right + 4 && spanOf(other).right >= left - 4)) {
          bar++;
        }
        of.set(run.key, bar);
        placed.push(run);
        waiting = waiting.filter((other) => other !== run);
        continue;
      }
      const [upper, lower] = waiting.flatMap((a) => waiting.filter((b) => clash(a, b)).map((b) => [a, b]))[0];
      const top = clash(upper, lower)!;
      const near = lower.bottoms.map((end) => end.x()).find((x) => Math.abs(x - top.x()) < lineGap)!;
      top.move(near + (top.x() > near ? lineGap : -lineGap) - top.x());
      nudges++;
      // It may stand elsewhere now, so the gap is laid anew.
      waiting = bent();
      placed = [];
    }
    deepest.set(row, Math.max(0, ...placed.map((run) => of.get(run.key)!)));
  }
  return { of, deepest };
}

/** Where the line of a family leaves a parent's box: the middle, or beside it when they have several families. */
function ports(families: Family[], middle: Map<string, number>): (family: Family, parentId: string) => number {
  const centre = (family: Family) => mean(family.children.map((c) => middle.get(c.id) ?? middle.get(`branches:${family.key}`)!));
  return (family, parentId) => {
    const own = families.filter((f) => f.parents.includes(parentId)).sort((a, b) => centre(a) - centre(b));
    return middle.get(parentId)! + (own.indexOf(family) - (own.length - 1) / 2) * barGap;
  };
}

interface Branches {
  height: number;
  arms: { child: Child; side: -1 | 1; y: number }[];
}

/** Children to the left and right of one line in turn, each with room for their notes under them. */
function layBranches(family: Family, notesOf: Map<string, PathMark[]>, boxHeight: number): Branches {
  const arms: Branches['arms'] = [];
  let top = 0;
  for (let i = 0; i < family.children.length; i += 2) {
    const pair = family.children.slice(i, i + 2);
    pair.forEach((child, n) => arms.push({ child, side: n === 0 ? -1 : 1, y: top + boxHeight / 2 }));
    top += boxHeight + Math.max(...pair.map((c) => notesOf.get(c.id)!.length)) * noteHeight + armGap;
  }
  return { height: top - armGap, arms };
}

function bandsOf(
  rows: Unit[][],
  couples: Couple[],
  rowOf: Map<string, number>,
  tops: number[],
  middle: Map<string, number>,
  { boxWidth, boxHeight }: Pick<KinshipChart, 'boxWidth' | 'boxHeight'>,
): ChartBand[] {
  return rows.flat().flatMap(({ members }) => {
    const beside = couples.filter((c) => members.includes(c.partnerId) && members.includes(c.selfId));
    // One band for those whom couples join to each other: parents of one child can stand between two of them.
    const groups: Couple[][] = [];
    for (const couple of beside) {
      const joined = groups.filter((group) => group.some((c) => [c.partnerId, c.selfId].some((id) => id === couple.partnerId || id === couple.selfId)));
      groups.push([couple, ...joined.flat()]);
      joined.forEach((group) => groups.splice(groups.indexOf(group), 1));
    }
    return groups.map((group) => {
      const paired = members.filter((id) => group.some((c) => c.partnerId === id || c.selfId === id));
      const xs = paired.map((id) => middle.get(id)!);
      const left = Math.min(...xs) - boxWidth / 2;
      return {
        key: `band:${paired.join('+')}`,
        x: left - bandReach,
        y: tops[rowOf.get(paired[0])!] - bandReach,
        width: Math.max(...xs) + boxWidth / 2 - left + 2 * bandReach,
        height: boxHeight + 2 * bandReach,
        ways: [...new Set(group.flatMap((c) => [...c.ways]))],
      };
    });
  });
}

/** "Daughter of John Hale and Mary Hale, adopted", or "Wife of Arthur Whitlock" for someone with no parents on the chart. */
function tieOf(id: string, view: KinshipView, children: Child[], couples: Couple[]): string | null {
  const self = personIn(view, id);
  const inRunning = (marks: PathMark[]) => marks.map(({ text }) => text.charAt(0).toLowerCase() + text.slice(1));
  const child = children.find((c) => c.id === id);
  const parts: string[] = [];
  if (child) {
    const parents = [...new Set(child.links.map((l) => l.parentPersonId))].map((p) => nameIn(view, p));
    parts.push(`${kinWord('child', self.sex)} of ${joinedList(parents)}`, ...inRunning(linkOf(view, child.links).marks));
  }
  for (const couple of couples.filter((c) => id === c.selfId || id === c.partnerId)) {
    const of = `${coupleWord(couple, self)} of ${nameIn(view, id === couple.selfId ? couple.partnerId : couple.selfId)}`;
    parts.push(parts.length > 0 ? of : capitalized(of), ...inRunning(coupleMarks(couple, true)));
  }
  return parts.join(', ') || null;
}

/** How wide a note is, by a guess from its longest text. */
function noteWidth({ marks }: ChartNote, boxWidth: number): number {
  return Math.min(widestNote(boxWidth), Math.max(...marks.map((mark) => mark.text.length)) * 7 + 20);
}

/** Moves the chart so that everything on it, notes, bands and lines too, starts at its top left corner. */
function framed(chart: Omit<KinshipChart, 'width'>): KinshipChart {
  const { boxes, bands, notes, boxWidth } = chart;
  const spans = [
    ...boxes.map((b) => [b.x, b.x + boxWidth]),
    ...bands.map((b) => [b.x, b.x + b.width]),
    ...notes.map((n) => [n.x - noteWidth(n, boxWidth) / 2, n.x + noteWidth(n, boxWidth) / 2]),
    ...chart.lines.map((l) => [...l.path.matchAll(/[MH](-?[\d.]+)/g)].map((command) => Number(command[1]))),
  ];
  const left = Math.min(...spans.flat());
  const right = Math.max(...spans.flat());
  const top = Math.min(...boxes.map((b) => b.y), ...bands.map((b) => b.y), ...notes.map((n) => n.y));
  const bottom = Math.max(chart.height, ...bands.map((b) => b.y + b.height), ...notes.map((n) => n.y + n.marks.length * noteHeight));
  const moved = <T extends { x: number; y: number }>(items: T[]): T[] => items.map((item) => ({ ...item, x: item.x - left, y: item.y - top }));
  const line = (l: ChartLine): ChartLine => ({ ...l, path: shiftPath(l.path, -left, -top) });
  return {
    ...chart,
    width: right - left,
    height: bottom - top,
    boxes: moved(boxes),
    bands: moved(bands),
    notes: moved(notes),
    lines: chart.lines.map(line),
    routes: chart.routes.map((lines) => lines.map(line)),
  };
}

function mean(values: number[]): number {
  return values.reduce((sum, value) => sum + value, 0) / values.length;
}
