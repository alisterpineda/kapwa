import { coupleMarks } from '../core/couples';
import { DescentFamilyView, PedigreeSlotView, PersonView, TreePersonView } from '../core/models';
import { factWords, label, unnamedPersonName } from '../core/labels';
import { lifeEventLine, lifeYears, preferredFact, relatedName } from '../persons/person-lines';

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

/** A person's name with their life years: "Antonio Alagon, born about 1891". */
function nameWithYears(person: TreePersonView): string {
  const years = lifeYears(person.life, { birth: 'born', death: 'died' });
  return years ? `${relatedName(person)}, ${years}` : relatedName(person);
}

/**
 * An ancestor's accessible name: "Father of Eleuterio Alagon: Antonio Alagon, born about 1891", saying "Father" only for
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

/** A descendant's accessible name: "Child of Antonio Alagon: Eleuterio Alagon, born 1920". */
export function descendantName(person: TreePersonView, parent: TreePersonView): string {
  return `Child of ${relatedName(parent)}: ${nameWithYears(person)}`;
}

/** A sibling's tie to the person whose row they stand beside: "Sibling of Antonio Alagon". */
export function siblingRelation(person: TreePersonView): string {
  return `Sibling of ${relatedName(person)}`;
}

/** A sibling's accessible name: "Sibling of Antonio Alagon: Maria Alagon, born 1871". */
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
 * born about 1890".
 */
export function partnerName(partner: TreePersonView, person: TreePersonView, family: DescentFamilyView): string {
  return `${partnerRelation(person, family)}: ${nameWithYears(partner)}`;
}

/**
 * A box's life line: the life years and the birthplace, "Born about 1891 · Maribojoc". With no birth
 * date the place comes first and is marked as the birthplace, "Born in Maribojoc · Died 1950", so it does not read as
 * where they died. Null when none of it is known or it is withheld.
 */
export function lifeLine(person: TreePersonView): string | null {
  const years = lifeYears(person.life, { birth: 'Born', death: 'Died' });
  const place = person.birthPlace?.name;
  if (!place) {
    return years;
  }
  if (person.life?.birth) {
    return `${years} · ${place}`;
  }
  return years ? `Born in ${place} · ${years}` : `Born in ${place}`;
}

/** The line under the name in a person's box. A narrow box, on a phone, has room for the life years alone. */
export function boxLife(person: TreePersonView, narrow: boolean): string | null {
  return narrow ? lifeYears(person.life, { birth: 'Born', death: 'Died' }) : lifeLine(person);
}

/**
 * The card's lines on the person's life, from their preferred birth and death: "Born 14 May 1912 in Ashmere" and "Died
 * 3 June 1950 in Calderwick", each with the parts that are known and left out when neither is.
 */
export function cardLifeLines(person: PersonView): string[] {
  return [lifeEventLine('Born', preferredFact(person, 'birth')), lifeEventLine('Died', preferredFact(person, 'death'))].filter((line) => line !== null);
}

/**
 * The person's occupations as written, each once: "Wheelwright, Farmer". One a child's record gives for them as the
 * parent is theirs too. Null when none is recorded.
 */
export function cardOccupations(person: PersonView): string | null {
  const values = person.facts.filter((f) => f.type === 'occupation').map((f) => f.untrusted.value);
  return [...new Set(values.filter(Boolean))].join(', ') || null;
}

/**
 * The person's military services in words, each wording once: "Private, Squadron 203; Corporal, H Company". Only
 * "Military service" when none has a force, unit or rank; null when none is recorded.
 */
export function cardMilitaryService(person: PersonView): string | null {
  const services = person.facts.filter((f) => f.type === 'military_service');
  if (services.length === 0) {
    return null;
  }
  const worded = services.map((f) => factWords(f.type, f.untrusted)).filter((words) => words !== null);
  return [...new Set(worded)].join('; ') || label('military_service');
}

/**
 * Where the tree offers to add a parent of the person in `slot`, at any depth: one action for both parents when
 * neither is drawn, else one in the empty parent's slot. A person with no parent drawn whose parents are recorded gets
 * none: the toggle shows them. A repeated person gets none either.
 */
export function addActionsFor(slot: PedigreeSlotView, slots: ReadonlyMap<number, PedigreeSlotView>): AddAction[] {
  const father = slot.number * 2;
  const mother = father + 1;
  const hasFather = slots.has(father);
  const hasMother = slots.has(mother);
  if (slot.repeated || (!hasFather && !hasMother && slot.parentsBeyond)) {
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
