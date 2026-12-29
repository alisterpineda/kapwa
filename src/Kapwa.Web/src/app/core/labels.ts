import type { FactDetails, LifeStatusView } from './models';
import { valueTerms } from './vocabulary';

const words: Record<string, string> = {
  baptism: 'Baptism',
  birth: 'Birth',
  marriage: 'Marriage',
  engagement: 'Engagement',
  marriage_intention: 'Intention to marry',
  separation: 'Separation',
  divorce: 'Divorce',
  annulment: 'Annulment',
  partnership: 'Partnership',
  civil: 'Civil',
  religious: 'Religious',
  customary: 'Customary',
  civil_union: 'Civil union',
  residence: 'Residence',
  occupation: 'Occupation',
  death: 'Death',
  burial: 'Burial',
  title: 'Title',
  given: 'Given name',
  middle: 'Middle name',
  surname: 'Surname',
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
  open: 'Open',
  closed: 'Closed',
  familysearch: 'FamilySearch',
  godparent: 'Godparent',
  witness: 'Witness',
  officiant: 'Officiant',
  other: 'Other',
};

const rolePlurals: Record<string, string> = {
  godparent: 'Godparents',
  witness: 'Witnesses',
  officiant: 'Officiants',
  other: 'Others named',
};

/** How an association reads from the side of the person who held the role, and from the side of the person it was held towards. */
const associationPhrases: Record<string, { held: string; about: string }> = {
  friend: { held: 'Friend of', about: 'Friend of' },
  neighbour: { held: 'Neighbour of', about: 'Neighbour of' },
  employer: { held: 'Employer of', about: 'Employed by' },
  enslaver: { held: 'Enslaver of', about: 'Enslaved by' },
  relative: { held: 'Relative of', about: 'Relative of' },
  other: { held: 'Associated with', about: 'Associated with' },
};

/**
 * What an association says before the other person's name, from one person's side: "Employer of" for the person who held
 * the role, "Employed by" for the person it was held towards.
 */
export function associationPhrase(role: string, side: 'held' | 'about'): string {
  return associationPhrases[role]?.[side] ?? `${label(role)} of`;
}

/** Whether an association role reads the same from both sides, so which person held it makes no difference to the words. */
export function readsBothWays(role: string): boolean {
  return associationPhrase(role, 'held') === associationPhrase(role, 'about');
}

/** What stands before the item at `at` where a sentence lists `count` of them: "a", "a and b", "a, b and c". */
export function listSeparator(at: number, count: number): string {
  if (at === 0) {
    return '';
  }
  return at === count - 1 ? ' and ' : ', ';
}

/** Items as a sentence lists them. */
export function joinedList(items: string[]): string {
  return items.map((item, at) => listSeparator(at, items.length) + item).join('');
}

/** A citation-name role for a line that lists several people with it: "Godparents", "Others named". */
export function rolePluralLabel(role: string): string {
  return rolePlurals[role] ?? `${label(role)}s`;
}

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

const nameTypeWords: Record<string, string> = {
  birth: 'Birth name',
  married: 'Married name',
  adoptive: 'Adoptive name',
  religious: 'Religious name',
};

/** What type of name a person's name is: "Birth name", "Also known as". */
export function nameTypeLabel(type: string): string {
  return nameTypeWords[type] ?? label(type);
}

/** A fact's value in words: a term the type lists through its label ("Civil union"), any other value as written. */
export function valueText(type: string, value: string | null | undefined): string | null {
  if (value === null || value === undefined || value === '') {
    return null;
  }
  return valueTerms(type)?.includes(value) ? label(value) : value;
}

/** What a fact holds in words: its value, else its rank, unit and force, those filled in, apart by commas; null with neither. */
export function factWords(type: string, text: FactDetails & { value: string | null }): string | null {
  return valueText(type, text.value) ?? ([text.rank, text.unit, text.militaryForce].filter((part) => part).join(', ') || null);
}

export function sexLabel(sex: string | null | undefined): string {
  return sex === 'male' || sex === 'female' || sex === 'other' ? sexWord(sex) : 'Sex unknown';
}

/** The word for a sex where a list or filter already says it is one: "Male", "Unknown". */
export function sexWord(sex: string | null | undefined): string {
  switch (sex) {
    case 'male':
      return 'Male';
    case 'female':
      return 'Female';
    case 'other':
      return 'Other';
    default:
      return 'Unknown';
  }
}

/**
 * How each derived life status reads and looks: the word a column or filter that already says it is a status shows,
 * the label that stands alone, the badge the people list gives it, and its dot there and beside a person's name.
 */
export const lifeStatusLooks: Record<
  LifeStatusView['status'],
  { word: string; label: string; badge: 'outline' | 'secondary'; badgeClass: string; dot: string; headerDot: string }
> = {
  living: { word: 'Living', label: 'Living', badge: 'outline', badgeClass: '', dot: 'bg-emerald-500', headerDot: 'bg-emerald-500' },
  deceased: { word: 'Deceased', label: 'Deceased', badge: 'secondary', badgeClass: '', dot: 'bg-muted-foreground', headerDot: 'bg-muted-foreground/50' },
  unknown: {
    word: 'Unknown',
    label: 'Life status unknown',
    badge: 'outline',
    badgeClass: 'text-muted-foreground',
    dot: 'border border-muted-foreground/60',
    headerDot: 'border border-muted-foreground/60',
  },
};

/** The derived status and why: "Living · born 1952", "Deceased · burial recorded", or "Life status unknown" alone when nothing says either way. */
export function lifeStatusLabel(status: LifeStatusView): string {
  const statusText = lifeStatusLooks[status.status].label;
  const basis = lifeBasisLabel(status);
  return basis === null ? statusText : `${statusText} · ${basis.charAt(0).toLowerCase()}${basis.slice(1)}`;
}

/** What a derived life status rests on, without the status: "Baptised 1985", "Death recorded"; null when it rests on nothing. */
function lifeBasisLabel(status: LifeStatusView): string | null {
  switch (status.reason) {
    case 'death':
      return 'Death recorded';
    case 'burial':
      return 'Burial recorded';
    case 'birth':
      return `Born ${status.year}`;
    case 'baptism':
      return `Baptised ${status.year}`;
    case 'own_fact':
      return `Recorded in ${status.year}`;
    case 'child':
      return `Child born by ${status.year}`;
    case 'parent_death':
      return `Parent died by ${status.year}`;
    case 'parent':
      return `Parent born by ${status.year}`;
    case 'conflict':
      return 'Dates too far apart';
    case 'no_dates':
      return null;
  }
}

/**
 * Whether the person's own facts say they have died. An inferred death is left out, since the public and guests may still be
 * shown the person as living.
 */
export function isDeadByOwnFacts(status: LifeStatusView | null): boolean {
  return status?.status === 'deceased' && ['death', 'burial', 'birth', 'baptism'].includes(status.reason);
}

// The word for the other person on a line, where role is the role that person has.
export function kinWord(role: 'parent' | 'child' | 'spouse' | 'partner' | 'sibling', sex: string | null | undefined): string {
  const gendered = sex === 'male' || sex === 'female';
  switch (role) {
    case 'parent':
      return gendered ? (sex === 'male' ? 'Father' : 'Mother') : 'Parent';
    case 'spouse':
      return gendered ? (sex === 'male' ? 'Husband' : 'Wife') : 'Spouse';
    case 'partner':
      return 'Partner';
    case 'child':
      return gendered ? (sex === 'male' ? 'Son' : 'Daughter') : 'Child';
    case 'sibling':
      return gendered ? (sex === 'male' ? 'Brother' : 'Sister') : 'Sibling';
  }
}

/** What a person with no name is called wherever a person's name is shown. */
export const unnamedPersonName = 'Unnamed person';

/** A person's initials for their avatar: the first letters of the first and last words of the name, or "?" with none. */
export function nameInitials(nameAsWritten: string | null | undefined): string {
  const words = (nameAsWritten ?? '').split(/\s+/).filter((w) => /\p{L}/u.test(w));
  if (words.length === 0) {
    return '?';
  }
  const letter = (word: string) => word.match(/\p{L}/u)![0].toUpperCase();
  return words.length === 1 ? letter(words[0]) : letter(words[0]) + letter(words[words.length - 1]);
}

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
