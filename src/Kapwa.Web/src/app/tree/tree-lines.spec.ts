import { describe, expect, it } from 'vitest';
import { DateView, PedigreeSlotView } from '../core/models';
import { addActionsFor, ancestorName, countsLine, descendantName, partnerName } from './tree-lines';

function year(sortDate: string, qualifier = 'exact'): DateView {
  return { normalized: sortDate, sortDate, qualifier, calendar: 'gregorian' };
}

function slot(number: number, name: string, sex: string, birth?: DateView, parentsBeyond = false): PedigreeSlotView {
  return {
    number,
    personId: `p${number}`,
    sex,
    moreParents: 0,
    untrusted: { nameAsWritten: name },
    life: birth ? { birth, death: null } : null,
    parentsBeyond,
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

/** The add actions of every slot, in slot order, as "name @ slot". */
function summary(slots: PedigreeSlotView[]): string[] {
  const byNumber = new Map(slots.map((s) => [s.number, s]));
  return [...slots].sort((a, b) => a.number - b.number).flatMap((s) => addActionsFor(s, byNumber).map((a) => `${a.name} @ ${a.slot}`));
}

describe('tree lines', () => {
  it('names an ancestor by their relation to the child beside them', () => {
    const [root, father, mother] = family;
    expect(ancestorName(father, root)).toBe('Father of Eleuterio Alagon: Antonio Alagon, b. about 1891');
    expect(ancestorName(root, undefined)).toBe('Eleuterio Alagon, b. 1917');
    expect(ancestorName({ ...father, sex: 'unknown' }, root)).toBe('Parent of Eleuterio Alagon: Antonio Alagon, b. about 1891');
    expect(ancestorName(mother, root)).toBe('Mother of Eleuterio Alagon: Aleja Ramasola');
    expect(descendantName(root, father)).toBe('Child of Antonio Alagon: Eleuterio Alagon, b. 1917');
  });

  it('names a partner as spouse when married and as co-parent otherwise', () => {
    const person = family[0];
    const wife = { personId: 'w1', sex: 'female', untrusted: { nameAsWritten: 'Test Wife One' }, life: { birth: year('1890-01-01', 'about'), death: null } };
    expect(partnerName(wife, person, true)).toBe('Spouse of Eleuterio Alagon: Test Wife One, b. about 1890');
    expect(partnerName(wife, person, false)).toBe('Co-parent with Eleuterio Alagon: Test Wife One, b. about 1890');
    expect(partnerName({ personId: 'u', sex: 'unknown', untrusted: { nameAsWritten: null } }, person, true)).toBe('Spouse of Eleuterio Alagon: Unnamed person');
  });

  it('offers to add a parent in every empty parent slot, however deep', () => {
    expect(summary(family)).toEqual([
      'Add father of Agustin Alagon @ 8',
      'Add mother of Agustin Alagon @ 9',
      'Add father of Tomasa Mendez @ 10',
      'Add mother of Tomasa Mendez @ 11',
      'Add father of Fulgencio Ramasola @ 12',
      'Add mother of Fulgencio Ramasola @ 13',
      'Add father of Fermina Faviosa @ 14',
      'Add mother of Fermina Faviosa @ 15',
    ]);
    expect(summary([...family, slot(8, 'Deep', 'male')])).toEqual(
      expect.arrayContaining(['Add father of Deep @ 16', 'Add mother of Deep @ 17', 'Add mother of Agustin Alagon @ 9']),
    );
    expect(summary(family.filter((s) => ![3, 6, 7].includes(s.number))).slice(0, 3)).toEqual([
      'Add mother of Eleuterio Alagon @ 3',
      'Add father of Agustin Alagon @ 8',
      'Add mother of Agustin Alagon @ 9',
    ]);
    const [mother] = addActionsFor(family[0], new Map([[1, family[0]], [2, family[1]]]));
    expect(mother.label).toBe('Add mother');
    expect(summary([family[0]])).toEqual(['Add father of Eleuterio Alagon @ 2', 'Add mother of Eleuterio Alagon @ 3']);
  });

  it('offers nothing where parents are recorded but not drawn yet', () => {
    expect(summary([slot(1, 'Root', 'male', undefined, true)])).toEqual([]);
  });

  it('sums up birthplace and citations on the last line', () => {
    expect(countsLine({ ...family[0], conclusions: 0 })).toBe('No conclusions yet');
    expect(countsLine({ ...family[0], conclusions: 3, cited: 1 })).toBe('1 of 3 cited');
    expect(countsLine({ ...family[0], conclusions: 3, cited: 3, birthPlace: { name: 'Maribojoc' } })).toBe('b. Maribojoc · 3 of 3 cited');
  });
});
