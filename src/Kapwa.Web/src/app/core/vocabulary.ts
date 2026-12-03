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

export const relationshipKinds: readonly string[] = ['parent_child', 'couple'];

export const parentChildTypes: readonly string[] = ['birth', 'adopted', 'foster', 'step', 'guardian', 'unknown'];

export const coupleTypes: readonly string[] = ['marriage', 'unknown'];

export const parentChildStatuses: readonly string[] = ['proven', 'challenged', 'disproven'];

export const folioSides: readonly string[] = ['recto', 'verso'];

/** The relationship types a relationship of this kind can have. */
export function relationshipTypesFor(kind: string): readonly string[] {
  return kind === 'parent_child' ? parentChildTypes : coupleTypes;
}

/** The boxes of a fact that a type uses. */
export type FactBox = 'value' | 'dateAsWritten' | 'date' | 'placeAsWritten' | 'place';

/** Which of a fact's boxes a type of fact uses. */
export function factBoxes(type: string): readonly FactBox[] {
  switch (type) {
    case 'baptism':
    case 'birth':
    case 'marriage':
    case 'burial':
      return ['dateAsWritten', 'date', 'placeAsWritten', 'place'];
    case 'death':
      return ['value', 'dateAsWritten', 'date', 'placeAsWritten', 'place'];
    case 'residence':
      return ['placeAsWritten', 'place', 'date'];
    case 'legitimacy':
    case 'occupation':
    case 'marital_status':
      return ['value', 'date'];
    default:
      return [];
  }
}

/** Whether a fact of this type is about each of its people alone, or about a pair of them together. */
export function factPeople(type: string): 'each' | 'pair' {
  return type === 'marriage' ? 'pair' : 'each';
}

/** What the value box of a fact of this type is called. */
export function valueLabel(type: string): string {
  return type === 'death' ? 'Cause' : type === 'marital_status' ? 'Status' : 'Value';
}

/** The part a person plays in a fact of this type. */
export function roleFor(type: string): string {
  if (type === 'birth' || type === 'baptism' || type === 'legitimacy') {
    return 'child';
  }
  return type === 'marriage' ? 'spouse' : 'subject';
}
