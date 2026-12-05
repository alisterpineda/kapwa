const words: Record<string, string> = {
  baptism: 'Baptism',
  birth: 'Birth',
  legitimacy: 'Legitimacy',
  marriage: 'Marriage',
  residence: 'Residence',
  marital_status: 'Marital status',
  occupation: 'Occupation',
  death: 'Death',
  burial: 'Burial',
  single: 'Single',
  married: 'Married',
  widowed: 'Widowed',
  separated: 'Separated',
  divorced: 'Divorced',
  title: 'Title',
  given: 'Given name',
  middle: 'Middle name',
  surname_prefix: 'Surname prefix',
  paternal_surname: 'Paternal surname',
  maternal_surname: 'Maternal surname',
  married_surname: 'Married surname',
  suffix: 'Suffix',
  nickname: 'Nickname',
  adopted: 'adopted',
  foster: 'foster',
  step: 'step',
  guardian: 'guardian',
  unknown: 'unknown',
  challenged: 'Challenged',
  disproven: 'Disproven',
  familysearch: 'FamilySearch',
};

// A stored term in plain words; a term with no item here shows its underscores as spaces and a capital.
export function label(term: string | null | undefined): string {
  if (term === null || term === undefined) {
    return '';
  }
  const listed = words[term];
  if (listed !== undefined) {
    return listed;
  }
  const spaced = term.replace(/_/g, ' ');
  return spaced.charAt(0).toUpperCase() + spaced.slice(1);
}

export function sexLabel(sex: string | null | undefined): string {
  switch (sex) {
    case 'male':
      return 'Male';
    case 'female':
      return 'Female';
    case 'other':
      return 'Other';
    default:
      return 'Sex unknown';
  }
}

export function livingLabel(status: string | null | undefined): string {
  switch (status) {
    case 'living':
      return 'Living';
    case 'deceased':
      return 'Deceased';
    default:
      return 'Living status unknown';
  }
}

// What a life line says in place of a death date, by living status.
export function livingInPlaceOfDeath(status: string | null | undefined): string {
  switch (status) {
    case 'living':
      return 'living';
    case 'deceased':
      return 'death not recorded';
    default:
      return 'living status unknown';
  }
}

// The word for the other person on a line, where role is the role that person has.
export function kinWord(role: 'parent' | 'child' | 'spouse' | 'sibling', sex: string | null | undefined): string {
  const gendered = sex === 'male' || sex === 'female';
  switch (role) {
    case 'parent':
      return gendered ? (sex === 'male' ? 'Father' : 'Mother') : 'Parent';
    case 'spouse':
      return gendered ? (sex === 'male' ? 'Husband' : 'Wife') : 'Spouse';
    case 'child':
      return gendered ? (sex === 'male' ? 'Son' : 'Daughter') : 'Child';
    case 'sibling':
      return gendered ? (sex === 'male' ? 'Brother' : 'Sister') : 'Sibling';
  }
}

/** What a person with no name is called wherever a person's name is shown. */
export const unnamedPersonName = 'Unnamed person';

const relationshipTypeWords: Record<string, string> = {
  birth: 'By birth',
  adopted: 'Adopted',
  foster: 'Foster',
  step: 'Step',
  guardian: 'Guardian',
  marriage: 'Marriage',
  unknown: 'Unknown',
};

/** A relationship type as the citation screen words it; `label` keeps its lower-case words for running text. */
export function relationshipTypeLabel(type: string): string {
  return relationshipTypeWords[type] ?? label(type);
}
