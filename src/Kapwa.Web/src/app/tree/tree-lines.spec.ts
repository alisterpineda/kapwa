import { describe, expect, it } from 'vitest';
import { CoupleMarkView, DateView, DescentFamilyView, PedigreeSlotView } from '../core/models';
import { addActionsFor, ancestorName, citedShare, countsLine, descendantName, evidenceOf, lifeLine, otherChildrenLine, partnerName, partnerRelation, siblingName, siblingRelation } from './tree-lines';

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

  it('names a partner by the couple and its marks', () => {
    const person = family[0];
    const wife = { personId: 'w1', sex: 'female', untrusted: { nameAsWritten: 'Test Wife One' }, life: { birth: year('1890-01-01', 'about'), death: null } };
    const mark = (type: string, date: string, kind: string | null = null): CoupleMarkView => ({ factId: `${type}${date}`, type, date: year(`${date}-01-01`), untrusted: { kind } });
    const married: DescentFamilyView = {
      kind: 'couple',
      coParents: [wife],
      children: [],
      couple: { relation: 'spouse', marks: [mark('marriage', '1914'), mark('divorce', '1930')] },
    };
    const partners: DescentFamilyView = {
      kind: 'couple',
      coParents: [wife],
      children: [],
      couple: { relation: 'partner', marks: [mark('partnership', '1920')] },
    };
    const coParents: DescentFamilyView = { kind: 'coParents', coParents: [wife], children: [] };
    expect(partnerRelation(person, married)).toBe('Spouse of Eleuterio Alagon · m. 1914 · div. 1930');
    expect(partnerRelation(person, partners)).toBe('Partner of Eleuterio Alagon · partner 1920');
    expect(partnerRelation(person, coParents)).toBe('Co-parent with Eleuterio Alagon');
    expect(partnerName(wife, person, married)).toBe('Spouse of Eleuterio Alagon · m. 1914 · div. 1930: Test Wife One, b. about 1890');
    expect(partnerName({ personId: 'u', sex: 'unknown', untrusted: { nameAsWritten: null } }, person, coParents)).toBe('Co-parent with Eleuterio Alagon: Unnamed person');
  });

  it('offers one "Add parents" for a person with neither parent, however deep, and names the one missing otherwise', () => {
    expect(summary(family)).toEqual([
      'Add parents of Agustin Alagon @ 8',
      'Add parents of Tomasa Mendez @ 10',
      'Add parents of Fulgencio Ramasola @ 12',
      'Add parents of Fermina Faviosa @ 14',
    ]);
    expect(summary([...family, slot(8, 'Deep', 'male')])).toEqual(
      expect.arrayContaining(['Add parents of Deep @ 16', 'Add mother of Agustin Alagon @ 9']),
    );
    expect(summary(family.filter((s) => ![3, 6, 7].includes(s.number))).slice(0, 3)).toEqual([
      'Add mother of Eleuterio Alagon @ 3',
      'Add parents of Agustin Alagon @ 8',
      'Add parents of Tomasa Mendez @ 10',
    ]);
    const [mother] = addActionsFor(family[0], new Map([[1, family[0]], [2, family[1]]]));
    expect(mother.label).toBe('Add mother');
    const [father] = addActionsFor(family[0], new Map([[1, family[0]], [3, family[2]]]));
    expect(father.label).toBe('Add father');
    expect(summary([family[0]])).toEqual(['Add parents of Eleuterio Alagon @ 2']);
  });

  it('offers nothing where parents are recorded but not drawn yet', () => {
    expect(summary([slot(1, 'Root', 'male', undefined, true)])).toEqual([]);
  });

  it('puts the years and the birthplace on one line', () => {
    expect(lifeLine({ ...family[1], birthPlace: { name: 'Maribojoc' } })).toBe('b. about 1891 · Maribojoc');
    expect(lifeLine(family[1])).toBe('b. about 1891');
    expect(lifeLine({ ...family[2], birthPlace: { name: 'Maribojoc' } })).toBe('b. Maribojoc');
    expect(lifeLine(family[2])).toBe('Dates not recorded');
    const diedIn1950 = { ...family[2], life: { birth: null, death: year('1950-01-01') }, birthPlace: { name: 'Maribojoc' } };
    expect(lifeLine(diedIn1950)).toBe('d. 1950 · b. Maribojoc');
    expect(lifeLine({ ...diedIn1950, life: { birth: year('1891-01-01'), death: year('1950-01-01') } })).toBe('1891 – 1950 · Maribojoc');
  });

  it('counts the cited facts and relationships on the last line', () => {
    expect(countsLine({ ...family[0], factsAndRelationships: 0 })).toBe('No facts or relationships yet');
    expect(countsLine({ ...family[0], factsAndRelationships: 3, cited: 1 })).toBe('1 of 3 cited');
    expect(countsLine({ ...family[0], factsAndRelationships: 3, cited: 3, birthPlace: { name: 'Maribojoc' } })).toBe('3 of 3 cited');
    expect(countsLine({ ...family[0], factsAndRelationships: 3, cited: 1 }, true)).toBe('1 of 3 facts and relationships cited');
    expect(countsLine({ ...family[0], factsAndRelationships: 0 }, true)).toBe('No facts or relationships yet');
  });

  it('calls the evidence weak when under two thirds of the facts and relationships are cited', () => {
    expect(evidenceOf({ ...family[0], factsAndRelationships: 0 })).toBe('none');
    expect(evidenceOf({ ...family[0], factsAndRelationships: 3, cited: 2 })).toBe('cited');
    expect(evidenceOf({ ...family[0], factsAndRelationships: 3, cited: 1 })).toBe('weak');
    expect(evidenceOf({ ...family[0], factsAndRelationships: 2, cited: 1 })).toBe('weak');
    expect(citedShare({ ...family[0], factsAndRelationships: 4, cited: 1 })).toBe(0.25);
    expect(citedShare({ ...family[0], factsAndRelationships: 0 })).toBeNull();
  });
});

describe("an ancestor's other children", () => {
  it('are counted in a line that says how to see them, and not mentioned when there are none', () => {
    expect(otherChildrenLine({ ...family[1], otherChildren: 3 })).toBe('3 other children. Centre the tree here to see them.');
    expect(otherChildrenLine({ ...family[1], otherChildren: 1 })).toBe('1 other child. Centre the tree here to see them.');
    expect(otherChildrenLine({ ...family[1], otherChildren: 0 })).toBeNull();
    expect(otherChildrenLine(family[1])).toBeNull();
    expect(otherChildrenLine(undefined)).toBeNull();
  });
});

describe('a sibling', () => {
  it('is named by whose sibling they are, with their life years', () => {
    expect(siblingRelation(family[1])).toBe('Sibling of Antonio Alagon');
    expect(siblingName(family[0], family[1])).toBe('Sibling of Antonio Alagon: Eleuterio Alagon, b. 1917');
    expect(siblingName(family[2], family[1])).toBe('Sibling of Antonio Alagon: Aleja Ramasola');
  });
});
