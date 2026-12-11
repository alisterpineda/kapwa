/** The terms the server accepts, in the order its vocabulary lists them. A test fails when a list differs from the server's. */

export const namePartTypes: readonly string[] = [
  'title',
  'given',
  'middle',
  'surname_prefix',
  'paternal_surname',
  'maternal_surname',
  'married_surname',
  'suffix',
  'nickname',
];

export const sexes: readonly string[] = ['male', 'female', 'unknown', 'other'];

export const livingStatuses: readonly string[] = ['living', 'deceased', 'unknown'];

export const factTypes: readonly string[] = [
  'baptism',
  'birth',
  'marriage',
  'residence',
  'occupation',
  'death',
  'burial',
];

export const eventFactTypes: readonly string[] = ['baptism', 'birth', 'marriage', 'death', 'burial'];

export const parentChildTypes: readonly string[] = ['birth', 'adopted', 'foster', 'step', 'guardian', 'unknown'];

export const parentChildStatuses: readonly string[] = ['proven', 'challenged', 'disproven'];

/** The boxes of a fact that a type uses. */
export type FactBox = 'value' | 'date' | 'place';

/**
 * One fact type: its kind, the boxes it uses, what its value is called, whether it is about each person or a pair,
 * whether that person or pair has it once, and the part a person plays.
 */
export interface FactTypeDefinition {
  type: string;
  kind: 'event' | 'state';
  boxes: readonly FactBox[];
  valueLabel: string | null;
  people: 'each' | 'pair';
  once: boolean;
  role: string;
}

/** One definition per fact type, in the server's order. A test fails when it differs from the server's. */
export const factTypeDefinitions: readonly FactTypeDefinition[] = [
  { type: 'baptism', kind: 'event', boxes: ['date', 'place'], valueLabel: null, people: 'each', once: true, role: 'child' },
  { type: 'birth', kind: 'event', boxes: ['date', 'place'], valueLabel: null, people: 'each', once: true, role: 'child' },
  { type: 'marriage', kind: 'event', boxes: ['date', 'place'], valueLabel: null, people: 'pair', once: true, role: 'spouse' },
  { type: 'residence', kind: 'state', boxes: ['place', 'date'], valueLabel: null, people: 'each', once: false, role: 'subject' },
  { type: 'occupation', kind: 'state', boxes: ['value', 'date'], valueLabel: 'Occupation', people: 'each', once: false, role: 'subject' },
  { type: 'death', kind: 'event', boxes: ['value', 'date', 'place'], valueLabel: 'Cause', people: 'each', once: true, role: 'subject' },
  { type: 'burial', kind: 'event', boxes: ['date', 'place'], valueLabel: null, people: 'each', once: true, role: 'subject' },
];

function definitionOf(type: string): FactTypeDefinition | undefined {
  return factTypeDefinitions.find((definition) => definition.type === type);
}

/** Which of a fact's boxes a type of fact uses. */
export function factBoxes(type: string): readonly FactBox[] {
  return definitionOf(type)?.boxes ?? [];
}

/** Whether a fact of this type is about each of its people alone, or about a pair of them together. */
export function factPeople(type: string): 'each' | 'pair' {
  return definitionOf(type)?.people ?? 'each';
}

/**
 * Whether a person, or for a pair type the same two people, has a fact of this type once, so a later one is another
 * version of the first.
 */
export function factOnce(type: string): boolean {
  return definitionOf(type)?.once ?? false;
}

/** What the value box of a fact of this type is called. */
export function valueLabel(type: string): string {
  return definitionOf(type)?.valueLabel ?? 'Value';
}

/** The part a person plays in a fact of this type. */
export function roleFor(type: string): string {
  return definitionOf(type)?.role ?? 'subject';
}
