/** The terms the server accepts, in the order its vocabulary lists them. A test fails when a list differs from the server's. */

export const namePartTypes: readonly string[] = [
  'title',
  'given',
  'middle',
  'surname',
  'surname_prefix',
  'paternal_surname',
  'maternal_surname',
  'married_surname',
  'suffix',
  'nickname',
];

/** The surname parts that say which surname they are. A name holding one takes no plain surname beside it. */
export const particularSurnamePartTypes: readonly string[] = ['paternal_surname', 'maternal_surname', 'married_surname'];

/** What a person's name is to them, which most names leave unsaid. */
export const nameTypes: readonly string[] = ['birth', 'married', 'adoptive', 'religious', 'also_known_as'];

export const sexes: readonly string[] = ['male', 'female', 'unknown', 'other'];

/** Who a person was in a citation, when they are neither a principal nor a principal's parent. */
export const citationNameRoles: readonly string[] = ['godparent', 'witness', 'officiant', 'other'];

/** The role an association record gives its from person towards its to person. */
export const associationRoles: readonly string[] = ['friend', 'neighbour', 'employer', 'enslaver', 'relative', 'other'];

export const externalIdSystems: readonly string[] = ['familysearch'];

export const factTypes: readonly string[] = [
  'baptism',
  'birth',
  'confirmation',
  'marriage',
  'engagement',
  'marriage_intention',
  'separation',
  'divorce',
  'annulment',
  'residence',
  'partnership',
  'occupation',
  'classification',
  'military_service',
  'death',
  'burial',
];

export const eventFactTypes: readonly string[] = [
  'baptism',
  'birth',
  'confirmation',
  'marriage',
  'engagement',
  'marriage_intention',
  'separation',
  'divorce',
  'annulment',
  'death',
  'burial',
];

export const parentChildTypes: readonly string[] = ['birth', 'adopted', 'foster', 'step', 'guardian', 'unknown'];

export const parentChildStatuses: readonly string[] = ['challenged', 'disproven'];

/** A possible match with none of these is open. */
export const possibleMatchStatuses: readonly string[] = ['disproven'];

/** Whether the question a memo asks is still open; a memo may leave it unsaid. */
export const memoStates: readonly string[] = ['open', 'closed'];

/** The boxes of a fact that a type uses. */
export type FactBox = 'value' | 'militaryForce' | 'unit' | 'rank' | 'date' | 'place';

/** The boxes that hold a free-text field only some types of fact take. */
export type FactDetailBox = 'militaryForce' | 'unit' | 'rank';

/** One detail box: which it is, its label and its hint. */
export interface FactDetailBoxDefinition {
  box: FactDetailBox;
  label: string;
  hint: string | null;
}

/** The boxes a military service takes instead of a value, in the order they are shown. */
export const factDetailBoxes: readonly FactDetailBoxDefinition[] = [
  { box: 'militaryForce', label: 'Military force', hint: 'Such as Royal Navy or Union Army.' },
  { box: 'unit', label: 'Unit', hint: null },
  { box: 'rank', label: 'Rank', hint: null },
];

/**
 * One fact type: its kind, the boxes it uses, what its value is called, whether it is about each person or a pair,
 * whether that person or pair has it once, the part a person plays, the terms its value takes (null for free text) and
 * whether it begins a couple, ends one or neither.
 */
export interface FactTypeDefinition {
  type: string;
  kind: 'event' | 'state';
  boxes: readonly FactBox[];
  valueLabel: string | null;
  people: 'each' | 'pair';
  once: boolean;
  role: string;
  valueTerms: readonly string[] | null;
  couple: 'begins' | 'ends' | 'none';
}

/** One definition per fact type, in the server's order. A test fails when it differs from the server's. */
export const factTypeDefinitions: readonly FactTypeDefinition[] = [
  { type: 'baptism', kind: 'event', boxes: ['date', 'place'], valueLabel: null, people: 'each', once: true, role: 'child', valueTerms: null, couple: 'none' },
  { type: 'birth', kind: 'event', boxes: ['date', 'place'], valueLabel: null, people: 'each', once: true, role: 'child', valueTerms: null, couple: 'none' },
  { type: 'confirmation', kind: 'event', boxes: ['date', 'place'], valueLabel: null, people: 'each', once: true, role: 'subject', valueTerms: null, couple: 'none' },
  { type: 'marriage', kind: 'event', boxes: ['value', 'date', 'place'], valueLabel: 'Kind', people: 'pair', once: false, role: 'spouse', valueTerms: ['civil', 'religious', 'customary', 'civil_union'], couple: 'begins' },
  { type: 'engagement', kind: 'event', boxes: ['date', 'place'], valueLabel: null, people: 'pair', once: false, role: 'partner', valueTerms: null, couple: 'none' },
  { type: 'marriage_intention', kind: 'event', boxes: ['value', 'date', 'place'], valueLabel: 'Kind', people: 'pair', once: false, role: 'partner', valueTerms: null, couple: 'none' },
  { type: 'separation', kind: 'event', boxes: ['date', 'place'], valueLabel: null, people: 'pair', once: false, role: 'spouse', valueTerms: null, couple: 'ends' },
  { type: 'divorce', kind: 'event', boxes: ['date', 'place'], valueLabel: null, people: 'pair', once: false, role: 'spouse', valueTerms: null, couple: 'ends' },
  { type: 'annulment', kind: 'event', boxes: ['date', 'place'], valueLabel: null, people: 'pair', once: false, role: 'spouse', valueTerms: null, couple: 'ends' },
  { type: 'residence', kind: 'state', boxes: ['place', 'date'], valueLabel: null, people: 'each', once: false, role: 'subject', valueTerms: null, couple: 'none' },
  { type: 'partnership', kind: 'state', boxes: ['value', 'place', 'date'], valueLabel: 'Kind', people: 'pair', once: false, role: 'partner', valueTerms: null, couple: 'begins' },
  { type: 'occupation', kind: 'state', boxes: ['value', 'date'], valueLabel: 'Occupation', people: 'each', once: false, role: 'subject', valueTerms: null, couple: 'none' },
  { type: 'classification', kind: 'state', boxes: ['value', 'date'], valueLabel: 'Classification', people: 'each', once: false, role: 'subject', valueTerms: null, couple: 'none' },
  { type: 'military_service', kind: 'state', boxes: ['militaryForce', 'unit', 'rank', 'place', 'date'], valueLabel: null, people: 'each', once: false, role: 'subject', valueTerms: null, couple: 'none' },
  { type: 'death', kind: 'event', boxes: ['value', 'date', 'place'], valueLabel: 'Cause', people: 'each', once: true, role: 'subject', valueTerms: null, couple: 'none' },
  { type: 'burial', kind: 'event', boxes: ['date', 'place'], valueLabel: null, people: 'each', once: true, role: 'subject', valueTerms: null, couple: 'none' },
];

function definitionOf(type: string): FactTypeDefinition | undefined {
  return factTypeDefinitions.find((definition) => definition.type === type);
}

/** Whether a fact of this type is an event, or a state that stands at a date. */
export function factKind(type: string): 'event' | 'state' {
  return definitionOf(type)?.kind ?? 'event';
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

/** The terms the value of a fact of this type takes, or null when its value is free text. */
export function valueTerms(type: string): readonly string[] | null {
  return definitionOf(type)?.valueTerms ?? null;
}

/** The part a person plays in a fact of this type. */
export function roleFor(type: string): string {
  return definitionOf(type)?.role ?? 'subject';
}
