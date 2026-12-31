import { FactView, PersonView } from '../core/models';
import { factDate, factPlace, joinKnown, preferredFact, relatedName, yearInLine } from '../persons/person-lines';

/** One short line about a person: what it is of, and what is known. */
export interface MeetLine {
  label: string;
  value: string;
}

/**
 * What introduces a person, in up to three lines: when and where they were born, or baptized when nothing says that;
 * whom they first married and in which year; and how many children they have. A line with nothing to say is left out.
 */
export function meetLines(person: PersonView): MeetLine[] {
  const born = whenAndWhere(preferredFact(person, 'birth'));
  const first = born ? { label: 'Born', value: born } : { label: 'Baptized', value: whenAndWhere(preferredFact(person, 'baptism')) };
  const children = new Set(person.relationships.filter((r) => r.role === 'parent' && r.status !== 'disproven').map((r) => r.otherPerson.personId));
  return [
    first,
    { label: 'Married', value: firstMarriage(person) },
    { label: 'Children', value: children.size > 0 ? String(children.size) : '' },
  ].filter((line) => line.value !== '');
}

function whenAndWhere(fact: FactView | undefined): string {
  return fact ? joinKnown([factDate(fact), factPlace(fact)]) : '';
}

/** The name of the person first married, with the year of that marriage. A reader from whom that person is masked is given no year. */
function firstMarriage(person: PersonView): string {
  for (const couple of person.couples) {
    const marriage = couple.marks.find((mark) => mark.type === 'marriage');
    if (marriage) {
      return joinKnown([relatedName(couple.person), marriage.date && yearInLine(marriage.date)]);
    }
  }
  return '';
}
