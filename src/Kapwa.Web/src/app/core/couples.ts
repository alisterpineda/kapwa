import { formatDate } from './dates';
import { label } from './labels';
import { CoupleMarkView } from './models';
import { valueTerms } from './vocabulary';

/** How a mark writes its date: in full as the person page does, or as the year alone as Tree view does. */
export type CoupleMarkForm = 'full' | 'year';

const endings: Record<string, string> = { separation: 'sep.', divorce: 'div.', annulment: 'ann.' };

/**
 * How a couple began and ended, one string per mark in the couple's order: "m. 17 November 1914 (civil)", "civil
 * union 2008", "partner 1920 (common law)", "sep. 1925", "div. 1930", "ann. 1931". A marriage or partnership with no
 * date gives no string; an ending with no date gives its bare abbreviation. A marriage's fixed kind follows the date in
 * lower case, a partnership's kind as written; a civil union is written in place of "m.".
 */
export function coupleMarks(marks: CoupleMarkView[], form: CoupleMarkForm): string[] {
  return marks.flatMap((mark) => {
    const date = mark.date ? (form === 'year' ? mark.date.sortDate.slice(0, 4) : formatDate(mark.date.normalized)) : null;
    const kind = mark.untrusted.kind;
    const ending = endings[mark.type];
    if (ending) {
      return [date ? `${ending} ${date}` : ending];
    }
    if (!date) {
      return [];
    }
    if (mark.type === 'marriage') {
      if (kind === 'civil_union') {
        return [`${label(kind).toLowerCase()} ${date}`];
      }
      const written = kind && (valueTerms('marriage')?.includes(kind) ? label(kind).toLowerCase() : kind);
      return [written ? `m. ${date} (${written})` : `m. ${date}`];
    }
    if (mark.type === 'partnership') {
      return [kind ? `partner ${date} (${kind})` : `partner ${date}`];
    }
    return [];
  });
}
