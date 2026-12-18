import { familySearchUrl } from './person-lines';

/** A FamilySearch tree person ID, four letters or digits, a hyphen and three more, standing on its own in the text. */
const familySearchId = /(?<![A-Za-z0-9-])([A-Za-z0-9]{4}-[A-Za-z0-9]{3})(?![A-Za-z0-9-])/;

/**
 * A FamilySearch tree person ID exactly as FamilySearch writes it, the only value the server takes for that system. A
 * server test holds this pattern, and the shape the problem below describes, to the server's own.
 */
const familySearchIdAlone = /^[A-Z0-9]{4}-[A-Z0-9]{3}$/;

/** What is wrong with a value for the system, the way the server would refuse it; null when the server takes it. */
export function externalIdProblem(system: string, value: string): string | null {
  if (system === 'familysearch' && !familySearchIdAlone.test(value)) {
    return 'A FamilySearch ID looks like LZ6M-QX4: four capital letters or digits, a hyphen and three more.';
  }
  return null;
}

/** Where an external ID's own page is, or null when its system has none. */
export function externalIdUrl(system: string, value: string): string | null {
  return system === 'familysearch' ? familySearchUrl(value) : null;
}

/**
 * The ID the text most likely means when it is not one as typed, such as the ID inside a pasted FamilySearch link or
 * one typed in lower case; null when the text already is an ID or holds none the system knows.
 */
export function suggestedExternalId(system: string, text: string): string | null {
  if (system !== 'familysearch') {
    return null;
  }
  const typed = text.trim();
  const found = familySearchId.exec(typed)?.[1]?.toUpperCase();
  return found && found !== typed ? found : null;
}
