import { joinedList, kinWord, label, relationshipTypeLabel } from '../core/labels';
import { KinshipConnectionView, KinshipLinkView, KinshipStepView, KinshipView, TreePersonView } from '../core/models';
import { capitalized, lifeYears, relatedName } from './person-lines';

/**
 * Something to know about the link between two people on a path, or about a couple: its type, that it is challenged,
 * or that the couple have parted. `partial` when it holds for some of the links only, which the text then names.
 */
export interface PathMark {
  kind: 'type' | 'challenged' | 'ended';
  text: string;
  partial?: boolean;
}

/** The link between a person on a path and whoever is above them. */
export interface PathLink {
  marks: PathMark[];
  /** Whether the line is dashed (non-birth or challenged). */
  dashed: boolean;
  /** Whether any of the underlying relationships is challenged. */
  challenged: boolean;
}

/** One person on a path below the top, with the link up. */
export interface PathRow extends PathLink {
  /** What the person is to whoever is above: "son", "daughter", "wife". */
  word: string;
  /** What whoever is above is to the person: "mother", "parents", "husband". */
  above: string;
  person: TreePersonView;
  /** Whether the person is the spouse or partner of whoever is above. */
  coupled?: boolean;
  /** The children who join a co-parent to whoever is above. */
  through?: SharedChildren;
}

/** The link from one stop of a walk to the next: "daughter of". */
export type PathHop = PathLink & { text: string };

/** The children two co-parents share, and the links to them from each parent and back. */
interface SharedChildren {
  people: TreePersonView[];
  from: (parentId: string) => PathHop;
  to: (parentId: string) => PathHop;
}

/** A connection laid out downwards: the shared ancestors on top, and below them the rows of each of the two sides. */
export interface Path {
  top: TreePersonView[];
  toPerson: PathRow[];
  toOther: PathRow[];
  /** For two co-parents, who both stand on top with nobody else on the path: a row for each child they share. */
  children: PathRow[];
}

/**
 * One stop on the way from one person to the other, and the link to the next. The last stop has none. A couple is one
 * stop, with what the first is to the second in `couple`: "husband of".
 */
export interface PathStop {
  people: TreePersonView[];
  couple?: PathHop;
  next: PathHop | null;
}

/** Someone the answer names. */
export function personIn(view: KinshipView, personId: string): TreePersonView {
  return view.people.find((p) => p.personId === personId)!;
}

export function nameIn(view: KinshipView, personId: string): string {
  return relatedName(personIn(view, personId));
}

/** What `self` is to the one they are in a couple with: "wife", "former husband". */
export function coupleWord({ relation, ended }: { relation: 'spouse' | 'partner'; ended: boolean }, self: TreePersonView): string {
  return `${ended ? 'former ' : ''}${kinWord(relation, self.sex).toLowerCase()}`;
}

/** What there is to know about a couple. That they have parted is left out where a word for them says it already. */
export function coupleMarks({ ended }: { ended: boolean }, worded = false): PathMark[] {
  return ended && !worded ? [{ kind: 'ended' as const, text: 'Former couple' }] : [];
}

function typeMark(type: string): string {
  return type === 'unknown' ? 'Unknown type' : relationshipTypeLabel(type);
}

/**
 * What `links` rest on. A mark that holds for some of them only names whom each of those is to: the parent, unless told
 * otherwise.
 */
export function linkOf(view: KinshipView, links: KinshipLinkView[], whose = (link: KinshipLinkView) => link.parentPersonId): PathLink {
  const marked = (kind: PathMark['kind'], text: string, holds: (link: KinshipLinkView) => boolean): PathMark[] => {
    const holding = links.filter(holds);
    if (holding.length === links.length) {
      return holding.length > 0 ? [{ kind, text }] : [];
    }
    return [...new Set(holding.map(whose))].map((id) => ({ kind, text: `${text} (${nameIn(view, id)})`, partial: true }));
  };
  const types = [...new Set(links.map((l) => l.relationshipType))].filter((type) => type !== 'birth');
  return {
    marks: [
      ...types.flatMap((type) => marked('type', typeMark(type), (l) => l.relationshipType === type)),
      ...marked('challenged', label('challenged'), (l) => l.status === 'challenged'),
    ],
    dashed: links.some((l) => l.relationshipType !== 'birth' || l.status === 'challenged'),
    challenged: links.some((l) => l.status === 'challenged'),
  };
}

export function layPath(view: KinshipView, connection: KinshipConnectionView): Path {
  const byId = new Map(view.people.map((p) => [p.personId, p]));
  const person = (personId: string) => byId.get(personId)!;

  const childWord = (personId: string) => kinWord('child', person(personId).sex).toLowerCase();
  const parentWord = (personId: string) => kinWord('parent', person(personId).sex).toLowerCase();

  const childRow = ({ personId, links }: KinshipStepView): PathRow => ({
    word: childWord(personId),
    above: links.length > 1 ? 'parents' : parentWord(links[0].parentPersonId),
    person: person(personId),
    ...linkOf(view, links),
  });

  const sharedChildren = (children: KinshipStepView[]): SharedChildren => {
    const childOf = new Map(children.flatMap((child) => child.links.map((link) => [link, child.personId])));
    const whose = children.length > 1 ? (link: KinshipLinkView) => childOf.get(link)! : undefined;
    const linkTo = (parentId: string) => linkOf(view, children.flatMap((c) => c.links).filter((l) => l.parentPersonId === parentId), whose);
    return {
      people: children.map((child) => person(child.personId)),
      from: (parentId) => ({ text: `${parentWord(parentId)} of`, ...linkTo(parentId) }),
      to: (parentId) => ({ text: `${children.length > 1 ? 'children' : childWord(children[0].personId)} of`, ...linkTo(parentId) }),
    };
  };

  const coupleRows = (side: 'person' | 'other'): PathRow[] => {
    const couple = connection.couple;
    if (couple?.side !== side) {
      return [];
    }
    const self = person(side === 'person' ? view.personId : view.otherPersonId);
    if (couple.children.length > 0) {
      const through = sharedChildren(couple.children);
      const { marks, dashed, challenged } = linkOf(view, couple.children.flatMap((c) => c.links));
      return [{ word: 'co-parent', above: 'co-parent', person: self, marks, dashed, challenged, through }];
    }
    const { relation, ended } = couple;
    if (relation === 'co_parent') {
      return [];
    }
    const word = (who: TreePersonView) => coupleWord({ relation, ended }, who);
    return [
      {
        word: word(self),
        above: word(person(couple.partnerPersonId)),
        coupled: true,
        person: self,
        marks: coupleMarks(couple, true),
        dashed: false,
        challenged: false,
      },
    ];
  };

  return {
    top: areCoParents(view, connection) ? [person(view.personId), person(view.otherPersonId)] : connection.ancestorIds.map(person),
    toPerson: [...connection.toPerson.map(childRow), ...coupleRows('person')],
    toOther: [...connection.toOther.map(childRow), ...coupleRows('other')],
    children: areCoParents(view, connection) ? connection.couple!.children.map(childRow) : [],
  };
}

/** Children by name, or by number when there are more than two. */
function childrenNames(children: TreePersonView[]): string {
  return children.length > 2 ? `${children.length} children` : joinedList(children.map(relatedName));
}

/** Whether the two compared are co-parents themselves: they share children, with no couple recorded between them. */
function areCoParents(view: KinshipView, { couple }: KinshipConnectionView): boolean {
  return !!couple && couple.children.length > 0 && (couple.partnerPersonId === view.personId || couple.partnerPersonId === view.otherPersonId);
}

/**
 * How the two are related, as a sentence that ends in the words for it, one for each way: "Tom Ellis is Grace Hale's" and
 * "wife", "first cousin". Of several ways it says the closest two that have a word of their own.
 */
export function kinTitle(view: KinshipView): { start: string; kin: string[] } {
  const name = (personId: string) => nameIn(view, personId);
  const person = name(view.personId);
  const other = name(view.otherPersonId);
  const [connection] = view.connections;
  if (view.connections.length > 1 || !areCoParents(view, connection)) {
    return { start: `${other} is ${person}'s`, kin: kinWords(view) };
  }
  const [child, ...more] = connection.couple!.children;
  return more.length > 0
    ? { start: `${person} and ${other} have`, kin: [`${more.length + 1} children together`] }
    : { start: `${person} and ${other} are ${name(child.personId)}'s`, kin: ['parents'] };
}

/** What the other person is to the first, by the closest two ways that have a word of their own: "wife", "first cousin". */
function kinWords(view: KinshipView): string[] {
  return [...new Set(view.connections.map((c) => c.kin))].slice(0, 2);
}

/** A path as one walk: up from the person to the shared ancestors, and down from them to the other; for two co-parents, by their children. */
export function pathStops({ top, toPerson, toOther, children }: Path): PathStop[] {
  if (children.length > 0) {
    const [person, other] = top;
    const { people, from, to } = [...toPerson, ...toOther][0].through!;
    return [
      { people: [person], next: from(person.personId) },
      { people, next: to(other.personId) },
      { people: [other], next: null },
    ];
  }

  const hop = ({ marks, dashed, challenged }: PathRow, word: string): PathHop => ({ marks, dashed, challenged, text: `${word} of` });
  // `joined` marks a stop whose link leads to their spouse or partner.
  const stops: (PathStop & { joined?: boolean })[] = [];
  // Each row leads to whoever is above it: the row before, or the top.
  for (let at = toPerson.length - 1; at >= 0; at--) {
    const row = toPerson[at];
    const above = toPerson[at - 1]?.person ?? top[0];
    stops.push({ people: [row.person], next: row.through?.from(row.person.personId) ?? hop(row, row.word), joined: row.coupled });
    if (row.through) {
      stops.push({ people: row.through.people, next: row.through.to(above.personId) });
    }
  }
  let people = top;
  for (const row of toOther) {
    stops.push({ people, next: row.through?.from(people[0].personId) ?? hop(row, row.above), joined: row.coupled });
    if (row.through) {
      stops.push({ people: row.through.people, next: row.through.to(row.person.personId) });
    }
    people = [row.person];
  }
  stops.push({ people, next: null });
  return stops.flatMap(({ joined, ...stop }, at): PathStop[] => {
    if (stops[at - 1]?.joined) {
      return [];
    }
    return joined ? [{ people: [...stop.people, ...stops[at + 1].people], couple: stop.next!, next: stops[at + 1].next }] : [stop];
  });
}

/** What the line under a name on a path says, either part null when it is not known. */
export interface KinLine {
  /** What the person is to the one the answer is told from: "Great-uncle". Null for that one themselves. */
  kin: string | null;
  years: string | null;
}

/** The line under `person`, by one connection alone or, without one, by the closest that names them. */
export function kinLine(view: KinshipView, person: TreePersonView, connection?: KinshipConnectionView): KinLine {
  const id = person.personId;
  const kin =
    id === view.otherPersonId
      ? (connection ?? view.connections[0]).kin
      : (connection ?? view.connections.find((c) => c.kinOf[id]))?.kinOf[id];
  return { kin: kin ? capitalized(kin) : null, years: lifeYears(person.life) };
}

/** Whether a person on a path is one of the two compared. */
export function isCompared(view: KinshipView, person: TreePersonView): boolean {
  return person.personId === view.personId || person.personId === view.otherPersonId;
}

/**
 * Why the two are what the title says, in a sentence: the ancestors they share, whom a couple joins them through, or how
 * far apart they are. Null when the title says it all, as for a mother, a husband or two co-parents.
 */
export function kinReason(view: KinshipView, connection: KinshipConnectionView): string | null {
  const name = (personId: string) => nameIn(view, personId);
  const { ancestorIds, couple, shared, kinOf } = connection;
  const through = (personId: string) => `Through ${name(personId)}, ${name(view.personId)}'s ${kinOf[personId]}.`;

  if (couple) {
    return kinOf[couple.partnerPersonId] ? through(couple.partnerPersonId) : null;
  }
  if (shared) {
    const ancestors = joinedList(ancestorIds.map(name));
    const one = ancestorIds.length === 1;
    return shared.toPerson === shared.toOther
      ? `They share ${one ? 'a ' : ''}${shared.toPerson}: ${ancestors}.`
      : `${ancestors} ${one ? 'is' : 'are'} ${name(view.personId)}'s ${shared.toPerson} and ${name(view.otherPersonId)}'s ${shared.toOther}.`;
  }
  const down = [...connection.toPerson, ...connection.toOther];
  if (down.length < 2) {
    return null;
  }
  return down.length === 2 ? through(down[0].personId) : `They are ${down.length} generations apart.`;
}

/** Each way the two are related, in a few words that tell it from the others: "First cousin" and whom it runs through. */
export function wayLabels(view: KinshipView): { kin: string; through: string | null }[] {
  const labels = view.connections.map((connection) => {
    const through = throughNames(view, connection);
    return { kin: capitalized(connection.kin), through: through.length > 0 ? `through ${joinedList(through)}` : null };
  });
  const alike = (a: number, b: number) => labels[a].kin === labels[b].kin && labels[a].through === labels[b].through;
  return labels.map(({ kin, through }, way) => {
    const same = labels.map((_, other) => other).filter((other) => other !== way && alike(way, other));
    if (same.length === 0) {
      return { kin, through };
    }
    // Ways to the same ancestors go by whoever is on this one alone, the nearest to the first person.
    const others = new Set(same.flatMap((other) => passedBelow(view, view.connections[other])));
    const own = passedBelow(view, view.connections[way]).find((id) => !others.has(id));
    return { kin, through: own ? [`through ${nameIn(view, own)}`, through?.replace('through', 'to')].filter(Boolean).join(', ') : through };
  });
}

/** Those a connection runs through below its ancestors, on the first person's side from them up and then on the other's. */
function passedBelow(view: KinshipView, { toPerson, toOther }: KinshipConnectionView): string[] {
  const compared = [view.personId, view.otherPersonId];
  return [...[...toPerson].reverse(), ...[...toOther].reverse()].map((s) => s.personId).filter((id) => !compared.includes(id));
}

/**
 * Whom a connection runs through, to tell it from the others: the ancestors who are neither of the two, or else the
 * partner, the co-parents' children or the first person down from the top. Empty when all of those are one of the two.
 */
function throughNames(view: KinshipView, connection: KinshipConnectionView): string[] {
  const between = (personId: string) => personId !== view.personId && personId !== view.otherPersonId;
  const name = (personId: string) => nameIn(view, personId);
  const ancestors = connection.ancestorIds.filter(between);
  if (ancestors.length > 0) {
    return ancestors.map(name);
  }
  const partnerId = connection.couple?.partnerPersonId;
  const children = connection.couple?.children ?? [];
  if (children.length > 0 && !(partnerId && between(partnerId))) {
    return [childrenNames(children.map((child) => personIn(view, child.personId)))];
  }
  const nearest = [partnerId, connection.toPerson[0]?.personId, connection.toOther[0]?.personId].find((id) => id !== undefined && between(id));
  return nearest ? [name(nearest)] : [];
}
