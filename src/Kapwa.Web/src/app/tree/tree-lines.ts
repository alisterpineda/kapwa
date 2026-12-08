import { PedigreeSlotView, TreePersonView } from '../core/models';
import { unnamedPersonName } from '../core/labels';
import { lifeYears, relatedName } from '../persons/person-lines';

/** A place on the tree where a missing parent can be added, for the person in the box beside it. */
export interface AddAction {
  personId: string;
  personName: string;
  /** "Add parents of <name>", "Add father" or "Add mother". */
  label: string;
  /** The first slot number the action fills. */
  first: number;
  /** The last slot number it fills: the mother's when it adds both parents, else the same as `first`. */
  last: number;
  /** The slot numbers as the page marks the cell: "8-9" for both parents' slots, "3" for one. */
  slot: string;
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

/**
 * A partner's accessible name, saying whose partner they are: "Spouse of Eleuterio Alagon: Test Wife One, b. about
 * 1890" for a marriage, "Co-parent with Eleuterio Alagon: …" for another parent of the person's children.
 */
export function partnerName(partner: TreePersonView, person: TreePersonView, marriage: boolean): string {
  return `${marriage ? 'Spouse of' : 'Co-parent with'} ${relatedName(person)}: ${nameWithYears(partner)}`;
}

/** The box's last line: the birthplace and how many of the person's conclusions are cited. */
export function countsLine(person: TreePersonView): string {
  const conclusions = person.conclusions ?? 0;
  if (conclusions === 0) {
    return 'No conclusions yet';
  }
  const cited = `${person.cited ?? 0} of ${conclusions} cited`;
  return person.birthPlace ? `b. ${person.birthPlace.name} · ${cited}` : cited;
}

/**
 * Where the tree offers to add a parent of the person in `slot`, at any depth: one action over both parents' slots when
 * the person has no parent recorded, or one in the empty slot when only one parent is drawn. A person whose parents
 * are recorded but not drawn gets none: the toggle shows them.
 */
export function addActionsFor(slot: PedigreeSlotView, slots: ReadonlyMap<number, PedigreeSlotView>): AddAction[] {
  const father = slot.number * 2;
  const mother = father + 1;
  const hasFather = slots.has(father);
  const hasMother = slots.has(mother);
  const base = { personId: slot.personId, personName: relatedName(slot) };
  if (!hasFather && !hasMother) {
    return slot.parentsBeyond
      ? []
      : [{ ...base, label: `Add parents of ${base.personName}`, first: father, last: mother, slot: `${father}-${mother}` }];
  }
  if (!hasFather) {
    return [{ ...base, label: 'Add father', first: father, last: father, slot: `${father}` }];
  }
  if (!hasMother) {
    return [{ ...base, label: 'Add mother', first: mother, last: mother, slot: `${mother}` }];
  }
  return [];
}
