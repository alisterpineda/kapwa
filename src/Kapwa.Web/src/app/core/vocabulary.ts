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
