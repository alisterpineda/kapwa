import { describe, expect, it } from 'vitest';
import { DateView, PedigreeSlotView } from '../core/models';
import { addActions, boxName } from './pedigree-lines';

function year(sortDate: string, qualifier = 'exact'): DateView {
  return { normalized: sortDate, sortDate, qualifier, calendar: 'gregorian' };
}

function slot(number: number, name: string, sex: string, birth?: DateView): PedigreeSlotView {
  return {
    number,
    personId: `p${number}`,
    sex,
    moreParents: 0,
    untrusted: { nameAsWritten: name },
    life: birth ? { birth, death: null } : null,
  };
}

const family: PedigreeSlotView[] = [
  slot(1, 'Eleuterio Alagon', 'male', year('1917-01-01')),
  slot(2, 'Antonio Alagon', 'male', year('1891-01-01', 'about')),
  slot(3, 'Aleja Ramasola', 'female'),
  slot(4, 'Agustin Alagon', 'male'),
  slot(5, 'Tomasa Mendez', 'female'),
  slot(6, 'Fulgencio Ramasola', 'male'),
  slot(7, 'Fermina Faviosa', 'female'),
];

const summary = (slots: PedigreeSlotView[]) =>
  addActions(slots).map((a) => `${a.label} @ ${a.slot}${a.personName ? ` (${a.personName})` : ''}`);

describe('pedigree lines', () => {
  it('names a box by its relation and places add actions where parents are missing', () => {
    const father = family[1];
    expect(boxName(father, family)).toBe('Father of Eleuterio Alagon: Antonio Alagon, b. about 1891');
    expect(boxName(family[0], family)).toBe('Eleuterio Alagon, b. 1917');
    expect(boxName({ ...father, sex: 'unknown' }, family)).toBe(
      'Parent of Eleuterio Alagon: Antonio Alagon, b. about 1891',
    );
    expect(boxName(family[2], family)).toBe('Mother of Eleuterio Alagon: Aleja Ramasola');

    expect(summary(family)).toEqual([
      'Add parents of Agustin Alagon @ 8-9 (Agustin Alagon)',
      'Add parents of Tomasa Mendez @ 10-11 (Tomasa Mendez)',
      'Add parents of Fulgencio Ramasola @ 12-13 (Fulgencio Ramasola)',
      'Add parents of Fermina Faviosa @ 14-15 (Fermina Faviosa)',
    ]);

    const withoutMotherSide = family.filter((s) => ![3, 6, 7].includes(s.number));
    expect(summary(withoutMotherSide)).toEqual([
      'Add mother @ 3 (Eleuterio Alagon)',
      'Add parents of Agustin Alagon @ 8-9 (Agustin Alagon)',
      'Add parents of Tomasa Mendez @ 10-11 (Tomasa Mendez)',
    ]);

    const withoutFermina = family.filter((s) => s.number !== 7);
    const actions = summary(withoutFermina);
    expect(actions).toContain('Add mother @ 7 (Aleja Ramasola)');
    expect(actions.some((a) => a.includes('Fermina Faviosa'))).toBe(false);

    expect(summary([family[0]])).toEqual(['Add parents of Eleuterio Alagon @ 2-3 (Eleuterio Alagon)']);
  });
});
