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
  'legitimacy',
  'marriage',
  'residence',
  'marital_status',
  'occupation',
  'death',
  'burial',
];

export const eventFactTypes: readonly string[] = ['baptism', 'birth', 'marriage', 'death', 'burial'];

export const maritalStatuses: readonly string[] = ['single', 'married', 'widowed', 'separated', 'divorced'];

export const parentChildTypes: readonly string[] = ['birth', 'adopted', 'foster', 'step', 'guardian', 'unknown'];

export const parentChildStatuses: readonly string[] = ['proven', 'challenged', 'disproven'];

export const folioSides: readonly string[] = ['recto', 'verso'];

/** The boxes of a fact that a type uses. */
export type FactBox = 'value' | 'date' | 'place';

/** One fact type: its kind, the boxes it uses, what its value is called, whether it is about each person or a pair, and the part a person plays. */
export interface FactTypeDefinition {
  type: string;
  kind: 'event' | 'state';
  boxes: readonly FactBox[];
  valueLabel: string | null;
  people: 'each' | 'pair';
  role: string;
}

/** One definition per fact type, in the server's order. A test fails when it differs from the server's. */
export const factTypeDefinitions: readonly FactTypeDefinition[] = [
  { type: 'baptism', kind: 'event', boxes: ['date', 'place'], valueLabel: null, people: 'each', role: 'child' },
  { type: 'birth', kind: 'event', boxes: ['date', 'place'], valueLabel: null, people: 'each', role: 'child' },
  { type: 'legitimacy', kind: 'state', boxes: ['value', 'date'], valueLabel: 'Legitimacy', people: 'each', role: 'child' },
  { type: 'marriage', kind: 'event', boxes: ['date', 'place'], valueLabel: null, people: 'pair', role: 'spouse' },
  { type: 'residence', kind: 'state', boxes: ['place', 'date'], valueLabel: null, people: 'each', role: 'subject' },
  { type: 'marital_status', kind: 'state', boxes: ['value', 'date'], valueLabel: 'Status', people: 'each', role: 'subject' },
  { type: 'occupation', kind: 'state', boxes: ['value', 'date'], valueLabel: 'Occupation', people: 'each', role: 'subject' },
  { type: 'death', kind: 'event', boxes: ['value', 'date', 'place'], valueLabel: 'Cause', people: 'each', role: 'subject' },
  { type: 'burial', kind: 'event', boxes: ['date', 'place'], valueLabel: null, people: 'each', role: 'subject' },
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

/** The value a new fact of this type starts with: the first marital status for a marital status, else nothing. */
export function startingValue(type: string): string {
  return type === 'marital_status' ? maritalStatuses[0] : '';
}

/** What the value box of a fact of this type is called. */
export function valueLabel(type: string): string {
  return definitionOf(type)?.valueLabel ?? 'Value';
}

/** The part a person plays in a fact of this type. */
export function roleFor(type: string): string {
  return definitionOf(type)?.role ?? 'subject';
}
