import { AudienceSettingsView } from '../core/models';

/** How much of a masked living person's given name or surname shows. */
export type NameForm = AudienceSettingsView['givenName'];

/** The checkboxes saying what else a masked living person shows. */
export type AlsoShowsKey = 'facts' | 'relationships' | 'photo' | 'notes' | 'externalIds' | 'citationsInFull';

/** Each checkbox, in the order the Access page lists them, with its label and the words that describe it. */
export const alsoShows: { key: AlsoShowsKey; label: string; words: string }[] = [
  { key: 'facts', label: 'Facts', words: 'their facts' },
  { key: 'relationships', label: 'Relationships', words: 'their relationships' },
  { key: 'photo', label: 'Photo', words: 'their photo' },
  { key: 'notes', label: 'Notes', words: 'the notes on their facts and relationships' },
  { key: 'externalIds', label: 'External IDs', words: 'their external IDs' },
  { key: 'citationsInFull', label: 'Citations in full', words: 'the citations naming them in full' },
];

/** The values a preset sets: the two name forms and every checkbox. */
export type PresetValues = Pick<AudienceSettingsView, 'givenName' | 'surname' | AlsoShowsKey>;

/** A named way of showing a masked person. */
export interface Preset {
  key: string;
  label: string;
  values: PresetValues;
}

/** A preset's values: the name forms given, relationships on and every other checkbox off. */
function namedOnly(givenName: NameForm, surname: NameForm): PresetValues {
  return { givenName, surname, facts: false, relationships: true, photo: false, notes: false, externalIds: false, citationsInFull: false };
}

export const presets: Preset[] = [
  { key: 'full-name', label: 'Full name', values: namedOnly('full', 'full') },
  { key: 'initial-and-surname', label: 'Initial and surname', values: namedOnly('initial', 'full') },
  { key: 'surname-only', label: 'Surname only', values: namedOnly('hidden', 'full') },
  { key: 'anonymous', label: 'Anonymous', values: namedOnly('hidden', 'hidden') },
];

/** The preset these settings match, or `custom` when they match none. */
export function presetOf(settings: AudienceSettingsView): string {
  const matches = (preset: Preset) => (Object.keys(preset.values) as (keyof PresetValues)[]).every((key) => preset.values[key] === settings[key]);
  return presets.find(matches)?.key ?? 'custom';
}
