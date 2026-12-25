import { AudienceSettingsView } from '../core/models';
import { copiesPersist, showsPublicMore, publicAccessSummary } from './access-summary';

const masked: AudienceSettingsView = { level: 'masked', sourceFiles: false, memos: false };
const visible: AudienceSettingsView = { level: 'visible', sourceFiles: false, memos: false };

describe('publicAccessSummary', () => {
  it('says how a masked person shows, then whether source files and memos show', () => {
    const living =
      "Living people will show as 'Living' and their surname, with their sex and family ties. Citations about them show unless they are private.";
    expect(publicAccessSummary(masked)).toBe(
      `Anyone with this site's address will be able to read the tree without signing in. ${living} No source files will show. No memos will show. ${copiesPersist}`,
    );
    expect(publicAccessSummary({ ...masked, sourceFiles: true })).toBe(
      `Anyone with this site's address will be able to read the tree without signing in. ${living} Source files will show. No memos will show. ${copiesPersist}`,
    );
    expect(publicAccessSummary({ ...masked, memos: true })).toContain('No source files will show. Memos will show unless they are private.');
  });

  it('keeps the full warning when visible', () => {
    expect(publicAccessSummary(visible)).toBe(
      `Anyone with this site's address will see every person in the tree, living people included: their names, dates, places and record images. No sign-in is needed. No memos will show. ${copiesPersist}`,
    );
    expect(publicAccessSummary({ ...visible, memos: true })).toContain('Memos will show unless they are private.');
  });
});

describe('copiesPersist', () => {
  it('ends what the public will see by saying that copies made by others stay', () => {
    expect(copiesPersist).toBe(
      'Search engines and archives may copy what the public can read, and their copies stay after you change these settings.',
    );
    for (const settings of [visible, masked]) {
      expect(publicAccessSummary(settings).endsWith(copiesPersist)).toBe(true);
    }
  });
});

describe('showsPublicMore', () => {
  const at = (settings: AudienceSettingsView, recentDeathYears: number | null = null, infersDeaths = false) => ({
    public: settings,
    recentDeathYears,
    infersDeaths,
  });

  it('tells a change that shows the public more from one that shows the same or less', () => {
    expect(showsPublicMore(at(masked), at(visible))).toBe(true);
    expect(showsPublicMore(at(masked), at({ ...masked, sourceFiles: true }))).toBe(true);
    expect(showsPublicMore(at(visible), at({ ...visible, sourceFiles: true }))).toBe(true);
    expect(showsPublicMore(at(masked), at({ ...masked, memos: true }))).toBe(true);
    expect(showsPublicMore(at(visible), at({ ...visible, memos: true }))).toBe(true);
    expect(showsPublicMore(at(masked, 25), at(masked, 10))).toBe(true);
    expect(showsPublicMore(at(masked, 25), at(masked, null))).toBe(true);
    expect(showsPublicMore(at(masked), at(masked, null, true))).toBe(true);
    expect(showsPublicMore(at(masked), at(masked, 25, true))).toBe(true);

    expect(showsPublicMore(at(masked), at(masked))).toBe(false);
    expect(showsPublicMore(at(visible), at(masked))).toBe(false);
    expect(showsPublicMore(at({ ...masked, sourceFiles: true }), at(masked))).toBe(false);
    expect(showsPublicMore(at({ ...masked, memos: true }), at(masked))).toBe(false);
    expect(showsPublicMore(at(masked), at(masked, 25))).toBe(false);
    expect(showsPublicMore(at(masked, 10), at(masked, 25))).toBe(false);
    expect(showsPublicMore(at(visible, 25), at(visible, null))).toBe(false);
    expect(showsPublicMore(at(masked, null, true), at(masked, null, true))).toBe(false);
    expect(showsPublicMore(at(masked, null, true), at(masked))).toBe(false);
    expect(showsPublicMore(at(visible), at(visible, null, true))).toBe(false);
    expect(showsPublicMore(at(visible, 25), at(masked, null))).toBe(false);
  });
});
