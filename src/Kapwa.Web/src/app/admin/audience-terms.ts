import { AudienceSettingsView } from '../core/models';

/** How much of a masked living person's given name or surname shows. */
export type NameForm = AudienceSettingsView['givenName'];

/** The checkboxes saying what else a masked living person shows. */
export type AlsoShowsKey = 'facts' | 'relationships' | 'photo' | 'notes' | 'externalIds' | 'citationsInFull';

/** Each checkbox, in the order the Access page lists them, with its label, description and the words that describe it. */
export const alsoShows: { key: AlsoShowsKey; label: string; description: string; words: string }[] = [
  { key: 'facts', label: 'Facts', description: 'Birth, residence, occupation, and other events', words: 'their facts' },
  { key: 'relationships', label: 'Relationships', description: 'Parents, spouses, and children in the tree', words: 'their relationships' },
  { key: 'photo', label: 'Photo', description: 'Primary portrait image', words: 'their photo' },
  { key: 'notes', label: 'Notes', description: 'Notes attached to facts and relationships', words: 'the notes on their facts and relationships' },
  { key: 'externalIds', label: 'External IDs', description: 'Links to external genealogy IDs', words: 'their external IDs' },
  { key: 'citationsInFull', label: 'Citations in full', description: 'Full source citations that name them', words: 'the citations naming them in full' },
];

/** The values a preset sets: the two name forms and every checkbox. */
export type PresetValues = Pick<AudienceSettingsView, 'givenName' | 'surname' | AlsoShowsKey>;

/** A named way of showing a masked person. */
export interface Preset {
  key: string;
  label: string;
  sample: string;
  values: PresetValues;
}

/** A preset's values: the name forms given, relationships on and every other checkbox off. */
function namedOnly(givenName: NameForm, surname: NameForm): PresetValues {
  return { givenName, surname, facts: false, relationships: true, photo: false, notes: false, externalIds: false, citationsInFull: false };
}

export const presets: Preset[] = [
  { key: 'full-name', label: 'Full name', sample: 'Elena Reyes', values: namedOnly('full', 'full') },
  { key: 'initial-and-surname', label: 'Initial and surname', sample: 'E. Reyes', values: namedOnly('initial', 'full') },
  { key: 'surname-only', label: 'Surname only', sample: 'Living Reyes', values: namedOnly('hidden', 'full') },
  { key: 'anonymous', label: 'Anonymous', sample: 'Living', values: namedOnly('hidden', 'hidden') },
];

/** How a sample living person ("Elena Reyes") renders under these settings. */
export function sampleLivingName(settings: AudienceSettingsView): string {
  if (settings.level === 'visible') return 'Elena Reyes';
  if (settings.level === 'hidden') return '(Not shown)';
  const given = settings.givenName === 'full' ? 'Elena' : settings.givenName === 'initial' ? 'E.' : '';
  const surname = settings.surname === 'full' ? 'Reyes' : settings.surname === 'initial' ? 'R.' : '';
  if (!given && !surname) return 'Living';
  if (!given) return `Living ${surname}`;
  if (!surname) return given;
  return `${given} ${surname}`;
}

/** The preset these settings match, or `custom` when they match none. */
export function presetOf(settings: AudienceSettingsView): string {
  const matches = (preset: Preset) => (Object.keys(preset.values) as (keyof PresetValues)[]).every((key) => preset.values[key] === settings[key]);
  return presets.find(matches)?.key ?? 'custom';
}
