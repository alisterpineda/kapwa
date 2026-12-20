import { coupleMarks } from '../core/couples';
import { DescentFamilyView, PedigreeSlotView, TreePersonView } from '../core/models';
import { unnamedPersonName } from '../core/labels';
import { lifeYears, relatedName } from '../persons/person-lines';

/** Where a parent can be added for the person in the box beside it: one missing parent's place, or both. */
export interface AddAction {
  personId: string;
  personName: string;
  /** "Add father" or "Add mother" by the slot, or "Add parents" for both. */
  label: string;
  /** The accessible name, saying whose parent: "Add father of Eleuterio Alagon". */
  name: string;
  /** The slot number the parent would fill: the father's when both are missing. */
  slot: number;
}

/** A person's name with their life years: "Antonio Alagon, b. about 1891". */
function nameWithYears(person: TreePersonView): string {
  const years = lifeYears(person.life);
  return years ? `${relatedName(person)}, ${years}` : relatedName(person);
}

/**
 * An ancestor's accessible name: "Father of Eleuterio Alagon: Antonio Alagon, b. about 1891", saying "Father" only for
 * a male in a father's slot and "Mother" only for a female in a mother's slot, and "Parent" otherwise; the name and
 * life years alone for the root.
 */
export function ancestorName(slot: PedigreeSlotView, child: TreePersonView | undefined): string {
  const self = nameWithYears(slot);
  if (slot.number === 1) {
    return self;
  }
  const fathersSlot = slot.number % 2 === 0;
  const word =
    fathersSlot && slot.sex === 'male' ? 'Father' : !fathersSlot && slot.sex === 'female' ? 'Mother' : 'Parent';
  return `${word} of ${child ? relatedName(child) : unnamedPersonName}: ${self}`;
}

/** A descendant's accessible name: "Child of Antonio Alagon: Eleuterio Alagon, b. 1920". */
export function descendantName(person: TreePersonView, parent: TreePersonView): string {
  return `Child of ${relatedName(parent)}: ${nameWithYears(person)}`;
}

/** A sibling's tie to the person whose row they stand beside: "Sibling of Antonio Alagon". */
export function siblingRelation(person: TreePersonView): string {
  return `Sibling of ${relatedName(person)}`;
}

/** A sibling's accessible name: "Sibling of Antonio Alagon: Maria Alagon, b. 1871". */
export function siblingName(sibling: TreePersonView, person: TreePersonView): string {
  return `${siblingRelation(person)}: ${nameWithYears(sibling)}`;
}

/**
 * A partner's tie to the person in the family: "Spouse of Eleuterio Alagon" or "Partner of Eleuterio Alagon" for a
 * couple, followed by its marks by year ("Spouse of Eleuterio Alagon · m. 1914 · div. 1930"), and "Co-parent with
 * Eleuterio Alagon" for other parents.
 */
export function partnerRelation(person: TreePersonView, family: DescentFamilyView): string {
  if (family.kind !== 'couple') {
    return `Co-parent with ${relatedName(person)}`;
  }
  const tie = `${family.couple.relation === 'partner' ? 'Partner of' : 'Spouse of'} ${relatedName(person)}`;
  return [tie, ...coupleMarks(family.couple.marks, 'year')].join(' · ');
}

/**
 * A partner's accessible name, saying whose partner they are: "Spouse of Eleuterio Alagon · m. 1914: Test Wife One,
 * b. about 1890".
 */
export function partnerName(partner: TreePersonView, person: TreePersonView, family: DescentFamilyView): string {
  return `${partnerRelation(person, family)}: ${nameWithYears(partner)}`;
}

/**
 * The box's life line: the life years and the birthplace, "b. about 1891 · Maribojoc". With no birth date the
 * place is marked as the birthplace, "d. 1950 · b. Maribojoc", so it does not read as where they died.
 */
export function lifeLine(person: TreePersonView): string {
  const years = lifeYears(person.life);
  const place = person.birthPlace?.name;
  if (!place) {
    return years ?? 'Dates not recorded';
  }
  const birthplace = person.life?.birth ? place : `b. ${place}`;
  return years ? `${years} · ${birthplace}` : birthplace;
}

/**
 * How many of the person's facts and relationships are cited: "3 of 9 cited" on the box's last line, "3 of 9 facts and
 * relationships cited" in full.
 */
export function countsLine(person: TreePersonView, inFull = false): string {
  const total = person.factsAndRelationships ?? 0;
  return total === 0
    ? 'No facts or relationships yet'
    : `${person.cited ?? 0} of ${total}${inFull ? ' facts and relationships' : ''} cited`;
}

/**
 * What an ancestor's card says of the children the tree does not draw from them, those with another partner or with
 * no other parent drawn: "3 other children. Centre the tree here to see them." Null when they have none.
 */
export function otherChildrenLine(slot: PedigreeSlotView | undefined): string | null {
  const count = slot?.otherChildren ?? 0;
  return count === 0 ? null : `${count} other ${count === 1 ? 'child' : 'children'}. Centre the tree here to see them.`;
}

/** The share of the person's facts and relationships that are cited, from 0 to 1, or null when they have none. */
export function citedShare(person: TreePersonView): number | null {
  const total = person.factsAndRelationships ?? 0;
  return total === 0 ? null : (person.cited ?? 0) / total;
}

/** How much of what is concluded about a person is cited: none concluded, all or most of it, or under two thirds. */
export type Evidence = 'none' | 'cited' | 'weak';

export function evidenceOf(person: TreePersonView): Evidence {
  const share = citedShare(person);
  return share === null ? 'none' : share < 2 / 3 ? 'weak' : 'cited';
}

/**
 * Where the tree offers to add a parent of the person in `slot`, at any depth: one action for both parents when
 * neither is drawn, else one in the empty parent's slot. A person with no parent drawn whose parents are recorded gets
 * none: the toggle shows them.
 */
export function addActionsFor(slot: PedigreeSlotView, slots: ReadonlyMap<number, PedigreeSlotView>): AddAction[] {
  const father = slot.number * 2;
  const mother = father + 1;
  const hasFather = slots.has(father);
  const hasMother = slots.has(mother);
  if (!hasFather && !hasMother && slot.parentsBeyond) {
    return [];
  }
  const personName = relatedName(slot);
  const action = (label: string, number: number): AddAction => ({
    personId: slot.personId,
    personName,
    label,
    name: `${label} of ${personName}`,
    slot: number,
  });
  if (!hasFather && !hasMother) {
    return [action('Add parents', father)];
  }
  return [...(hasFather ? [] : [action('Add father', father)]), ...(hasMother ? [] : [action('Add mother', mother)])];
}
