import { kinWord, label } from '../core/labels';
import { KinshipConnectionView, KinshipLinkView, KinshipStepView, KinshipView, RelatedPersonView } from '../core/models';
import { joinKnown, relatedName } from './person-lines';

/** One box of a path below the top one, and what the link that leads down to it says. */
export interface PathRow {
  /** What the person is to whoever is in the box above: "son", "daughter", "wife". */
  word: string;
  marks: string[];
  challenged: string | null;
  person: RelatedPersonView;
}

/**
 * A connection laid out downwards: the shared ancestors on top, and a column of rows for each of the two sides that
 * has any, the person's side first.
 */
export function pathColumns(view: KinshipView, connection: KinshipConnectionView): { top: RelatedPersonView[]; columns: PathRow[][] } {
  const byId = new Map(view.people.map((p) => [p.personId, p]));
  const person = (personId: string) => byId.get(personId)!;

  /** The row of `personId`, marked by what their links up rest on. A mark that holds for some links only names the parent. */
  const row = (personId: string, word: string, links: KinshipLinkView[]): PathRow => {
    const marked = (mark: string, holds: (link: KinshipLinkView) => boolean): string[] => {
      const holding = links.filter(holds);
      if (holding.length === links.length) {
        return holding.length > 0 ? [mark] : [];
      }
      return holding.map((link) => `${mark} (${relatedName(person(link.parentPersonId))})`);
    };
    const types = [...new Set(links.map((l) => l.relationshipType))].filter((type) => type !== 'birth');
    const challenged = marked(label('challenged'), (l) => l.status === 'challenged');
    return {
      word: word.toLowerCase(),
      marks: [
        ...types.flatMap((type) => marked(label(type), (l) => l.relationshipType === type)),
        ...marked('no citation', (l) => l.unsourced),
      ],
      challenged: joinKnown(challenged) || null,
      person: person(personId),
    };
  };
  const childRow = (step: KinshipStepView) => row(step.personId, kinWord('child', person(step.personId).sex), step.links);

  const coupleRows = (side: 'person' | 'other'): PathRow[] => {
    const couple = connection.couple;
    if (couple?.side !== side) {
      return [];
    }
    const selfId = side === 'person' ? view.personId : view.otherPersonId;
    const self = person(selfId);
    // Co-parents are joined by their child: down to the child, then up to the other parent of the two.
    if (couple.relation === 'co_parent') {
      const child = couple.child!;
      const linkTo = (parentId: string) => child.links.filter((l) => l.parentPersonId === parentId);
      return [
        row(child.personId, kinWord('child', person(child.personId).sex), linkTo(couple.partnerPersonId)),
        row(selfId, kinWord('parent', self.sex), linkTo(selfId)),
      ];
    }
    const word = `${couple.ended ? 'former ' : ''}${kinWord(couple.relation, self.sex)}`;
    return [{ word: word.toLowerCase(), marks: couple.unsourced ? ['no citation'] : [], challenged: null, person: self }];
  };

  const column = (side: 'person' | 'other', steps: KinshipStepView[]) => [...steps.map(childRow), ...coupleRows(side)];

  return {
    top: connection.ancestorIds.map(person),
    columns: [column('person', connection.toPerson), column('other', connection.toOther)].filter((rows) => rows.length > 0),
  };
}

/**
 * Whom a connection runs through, to tell it from the others: the ancestors who are neither of the two, or else the
 * partner, the co-parents' child or the first person down from the top. Empty when all of those are one of the two.
 */
export function throughNames(view: KinshipView, connection: KinshipConnectionView): string[] {
  const between = (personId: string) => personId !== view.personId && personId !== view.otherPersonId;
  let through = connection.ancestorIds.filter(between);
  if (through.length === 0) {
    const nearest = [
      connection.couple?.partnerPersonId,
      connection.couple?.child?.personId,
      connection.toPerson[0]?.personId,
      connection.toOther[0]?.personId,
    ].find((id) => id !== undefined && between(id));
    through = nearest ? [nearest] : [];
  }
  return through.map((id) => relatedName(view.people.find((p) => p.personId === id)!));
}
