import { DescendantView, DescentCoupleView } from '../core/models';

/** A person on the descendants side of the tree, named by their ID unless a name is given. */
export function descendant(
  personId: string,
  families: DescendantView['families'] = [],
  childrenBeyond = false,
  name: string = personId,
): DescendantView {
  return { person: { personId, sex: 'male', untrusted: { nameAsWritten: name } }, families, childrenBeyond };
}

/** A couple family's kind and tie, spread into a family: a spouse couple with no marks. */
export const spouseCouple: { kind: 'couple'; couple: DescentCoupleView } = { kind: 'couple', couple: { relation: 'spouse', marks: [] } };
