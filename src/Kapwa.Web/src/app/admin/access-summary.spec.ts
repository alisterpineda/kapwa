import { AudienceSettingsView } from '../core/models';
import { audienceAccessSummary, copiesPersist, showsVisitorsMore, visitorAccessSummary } from './access-summary';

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
      `Anyone with this site's address will be able to read the tree without signing in. Living people will show as 'Living' and their surname, with their relationships and nothing else. No source files will show. ${copiesPersist}`,
    );
    expect(visitorAccessSummary({ ...surnameOnly, givenName: 'full', surname: 'full', relationships: false, sourceFiles: true })).toBe(
      `Anyone with this site's address will be able to read the tree without signing in. Living people will show as their name as written, and nothing else. Source files will show. ${copiesPersist}`,
    );
    expect(visitorAccessSummary({ ...surnameOnly, givenName: 'initial', surname: 'initial', facts: true, photo: true })).toContain(
      'Living people will show as their initials, with their facts, their relationships and their photo and nothing else.',
    );
    expect(visitorAccessSummary({ ...surnameOnly, givenName: 'initial' })).toContain('as the initial of their given name and their surname,');
    expect(visitorAccessSummary({ ...surnameOnly, surname: 'hidden' })).toContain("as 'Living', with");
  });

  it('says living people do not show at all when hidden, and keeps the full warning when visible', () => {
    expect(visitorAccessSummary({ ...surnameOnly, level: 'hidden', sourceFiles: true })).toBe(
      `Anyone with this site's address will be able to read the tree without signing in. Living people will not show at all. Source files will show. ${copiesPersist}`,
    );
    expect(visitorAccessSummary({ ...surnameOnly, level: 'visible' })).toBe(
      `Anyone with this site's address will see every person in the tree, living people included: their names, dates, places and record images. No sign-in is needed. ${copiesPersist}`,
    );
  });
});

describe('copiesPersist', () => {
  it('ends what visitors will see by saying that copies made by others stay', () => {
    expect(copiesPersist).toBe(
      'Search engines and archives may copy what visitors can read, and their copies stay after you change these settings.',
    );
    for (const level of ['visible', 'masked', 'hidden'] as const) {
      const settings = { ...surnameOnly, level };
      expect(visitorAccessSummary(settings).endsWith(copiesPersist)).toBe(true);
      expect(audienceAccessSummary('Visitors', settings)).not.toContain(copiesPersist);
    }
  });
});

describe('showsVisitorsMore', () => {
  const at = (visitors: AudienceSettingsView, recentDeathYears: number | null = null) => ({ visitors, recentDeathYears });

  it('tells a change that shows visitors more from one that shows the same or less', () => {
    const hidden = { ...surnameOnly, level: 'hidden' as const };
    const visible = { ...surnameOnly, level: 'visible' as const };

    expect(showsVisitorsMore(at(hidden), at(surnameOnly))).toBe(true);
    expect(showsVisitorsMore(at(surnameOnly), at(visible))).toBe(true);
    expect(showsVisitorsMore(at(surnameOnly), at({ ...surnameOnly, sourceFiles: true }))).toBe(true);
    expect(showsVisitorsMore(at(visible), at({ ...visible, sourceFiles: true }))).toBe(true);
    expect(showsVisitorsMore(at(surnameOnly), at({ ...surnameOnly, givenName: 'initial' }))).toBe(true);
    expect(showsVisitorsMore(at(surnameOnly), at({ ...surnameOnly, facts: true }))).toBe(true);
    expect(showsVisitorsMore(at(surnameOnly, 25), at(surnameOnly, 10))).toBe(true);
    expect(showsVisitorsMore(at(surnameOnly, 25), at(surnameOnly, null))).toBe(true);

    expect(showsVisitorsMore(at(surnameOnly), at(surnameOnly))).toBe(false);
    expect(showsVisitorsMore(at(visible), at(surnameOnly))).toBe(false);
    expect(showsVisitorsMore(at(surnameOnly), at({ ...surnameOnly, surname: 'initial' }))).toBe(false);
    expect(showsVisitorsMore(at({ ...surnameOnly, photo: true }), at(surnameOnly))).toBe(false);
    expect(showsVisitorsMore(at(surnameOnly), at(surnameOnly, 25))).toBe(false);
    expect(showsVisitorsMore(at(surnameOnly, 10), at(surnameOnly, 25))).toBe(false);
    expect(showsVisitorsMore(at(hidden), at({ ...hidden, givenName: 'full', surname: 'full', facts: true }))).toBe(false);
    expect(showsVisitorsMore(at(visible, 25), at(visible, null))).toBe(false);
    expect(showsVisitorsMore(at(visible, 25), at(surnameOnly, null))).toBe(false);
  });
});
