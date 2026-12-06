import { PedigreeSlotView } from '../core/models';
import { unnamedPersonName } from '../core/labels';
import { lifeYears, relatedName } from '../persons/person-lines';

/** The generations, counting the root as the first, whose people get an action to add a missing parent. */
const generationsWithAddActions = 3;

/** A place on the chart where a missing parent can be added, for the person in the box beside it. */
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

/**
 * A box's accessible name: "Father of Eleuterio Alagon: Antonio Alagon, b. about 1891" above the root, saying
 * "Father" only for a male in a father's slot and "Mother" only for a female in a mother's slot, and "Parent"
 * otherwise; the name and life years alone for the root.
 */
export function boxName(slot: PedigreeSlotView, slots: readonly PedigreeSlotView[]): string {
  const years = lifeYears(slot.life);
  const self = years ? `${relatedName(slot)}, ${years}` : relatedName(slot);
  if (slot.number === 1) {
    return self;
  }
  const child = slots.find((s) => s.number === Math.floor(slot.number / 2));
  const fathersSlot = slot.number % 2 === 0;
  const word =
    fathersSlot && slot.sex === 'male' ? 'Father' : !fathersSlot && slot.sex === 'female' ? 'Mother' : 'Parent';
  return `${word} of ${child ? relatedName(child) : unnamedPersonName}: ${self}`;
}

/**
 * Where the chart offers to add a parent, in slot order: for each person in the first three generations, one action
 * over both parents' slots when neither parent is in the chart, or one in the empty slot when one parent is.
 */
export function addActions(slots: readonly PedigreeSlotView[]): AddAction[] {
  const byNumber = new Map(slots.map((s) => [s.number, s]));
  const lastNumber = 2 ** generationsWithAddActions - 1;
  return [...slots]
    .filter((s) => s.number <= lastNumber)
    .sort((a, b) => a.number - b.number)
    .flatMap((person): AddAction[] => {
      const father = person.number * 2;
      const mother = father + 1;
      const base = { personId: person.personId, personName: relatedName(person) };
      const hasFather = byNumber.has(father);
      const hasMother = byNumber.has(mother);
      if (!hasFather && !hasMother) {
        return [{ ...base, label: `Add parents of ${base.personName}`, first: father, last: mother, slot: `${father}-${mother}` }];
      }
      if (!hasFather) {
        return [{ ...base, label: 'Add father', first: father, last: father, slot: `${father}` }];
      }
      if (!hasMother) {
        return [{ ...base, label: 'Add mother', first: mother, last: mother, slot: `${mother}` }];
      }
      return [];
    });
}
