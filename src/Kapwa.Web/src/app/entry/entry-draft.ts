import { readPreference, removePreference, writePreference } from '../core/preferences';
import { EntryForm, emptyForm } from './entry-form';

/** What was typed on the screen and left unsaved, with when it was kept. */
export interface EntryDraft {
  form: EntryForm;
  /** Milliseconds since the epoch. */
  savedAt: number;
}

/** The place a draft is kept: one for a new entry, and one for each stored entry. */
export function draftKey(citationId: string | null): string {
  return `kapwa.entryDraft.${citationId ?? 'new'}`;
}

export function saveDraft(key: string, form: EntryForm): void {
  const draft: EntryDraft = { form, savedAt: Date.now() };
  writePreference(key, JSON.stringify(draft));
}

/** The draft kept under the key, or null when there is none or what is kept cannot be read. */
export function readDraft(key: string): EntryDraft | null {
  const text = readPreference(key);
  if (text === null) {
    return null;
  }
  try {
    const draft = JSON.parse(text) as Partial<EntryDraft> | null;
    if (draft && typeof draft.savedAt === 'number' && hasFormShape(draft.form)) {
      return { form: draft.form, savedAt: draft.savedAt };
    }
    return null;
  } catch {
    return null;
  }
}

/** Whether what was kept has every part of the form as the form has it now, so a draft from an older screen is not opened. */
function hasFormShape(kept: unknown): kept is EntryForm {
  if (typeof kept !== 'object' || kept === null) {
    return false;
  }
  return Object.entries(emptyForm()).every(([part, blank]) => {
    const value = (kept as Record<string, unknown>)[part];
    return Array.isArray(blank) ? Array.isArray(value) : typeof value === 'object' && value !== null && !Array.isArray(value);
  });
}

export function clearDraft(key: string): void {
  removePreference(key);
}
