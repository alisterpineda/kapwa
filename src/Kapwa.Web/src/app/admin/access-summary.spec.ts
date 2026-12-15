import { AudienceSettingsView } from '../core/models';
import { visitorAccessSummary } from './access-summary';

const surnameOnly: AudienceSettingsView = {
  level: 'masked',
  givenName: 'hidden',
  surname: 'full',
  facts: false,
  relationships: true,
  photo: false,
  notes: false,
  externalIds: false,
  citationsInFull: false,
  sourceFiles: false,
};

describe('visitorAccessSummary', () => {
  it('names the masked name form and what else shows, then whether source files show', () => {
    expect(visitorAccessSummary(surnameOnly)).toBe(
      "Anyone with this site's address will be able to read the tree without signing in. Living people will show as 'Living' and their surname, with their relationships and nothing else. No source files will show.",
    );
    expect(visitorAccessSummary({ ...surnameOnly, givenName: 'full', surname: 'full', relationships: false, sourceFiles: true })).toBe(
      "Anyone with this site's address will be able to read the tree without signing in. Living people will show as their name as written, and nothing else. Source files will show.",
    );
    expect(visitorAccessSummary({ ...surnameOnly, givenName: 'initial', surname: 'initial', facts: true, photo: true })).toContain(
      'Living people will show as their initials, with their facts, their relationships and their photo and nothing else.',
    );
    expect(visitorAccessSummary({ ...surnameOnly, givenName: 'initial' })).toContain('as the initial of their given name and their surname,');
    expect(visitorAccessSummary({ ...surnameOnly, surname: 'hidden' })).toContain("as 'Living', with");
  });

  it('says living people do not show at all when hidden, and keeps the full warning when visible', () => {
    expect(visitorAccessSummary({ ...surnameOnly, level: 'hidden', sourceFiles: true })).toBe(
      "Anyone with this site's address will be able to read the tree without signing in. Living people will not show at all. Source files will show.",
    );
    expect(visitorAccessSummary({ ...surnameOnly, level: 'visible' })).toBe(
      "Anyone with this site's address will see every person in the tree, living people included: their names, dates, places and record images. No sign-in is needed.",
    );
  });
});
