import { describe, expect, it } from 'vitest';
import { CoupleMarkView, DateView, DescentFamilyView, FactDetails, FactView, PedigreeSlotView, PersonView, PossibleMatchView } from '../core/models';
import { addActionsFor, ancestorName, cardLifeLines, cardMilitaryService, cardOccupations, cardPossibleMatches, descendantName, lifeLine, partnerName, partnerRelation, siblingName, siblingRelation } from './tree-lines';
import { personView, possibleMatchView } from '../testing/person';
import { spouseCouple, throughMatch } from '../testing/tree';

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
    expect(ancestorName(father, root)).toBe('Father of Eleuterio Alagon: Antonio Alagon, born about 1891');
    expect(ancestorName(root, undefined)).toBe('Eleuterio Alagon, born 1917');
    expect(ancestorName({ ...father, sex: 'unknown' }, root)).toBe('Parent of Eleuterio Alagon: Antonio Alagon, born about 1891');
    expect(ancestorName(mother, root)).toBe('Mother of Eleuterio Alagon: Aleja Ramasola');
    expect(descendantName(root, father, { kind: 'unrecorded', coParents: [], children: [] })).toBe('Child of Antonio Alagon: Eleuterio Alagon, born 1917');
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
    expect(partnerName(wife, person, married)).toBe('Spouse of Eleuterio Alagon · m. 1914 · div. 1930: Test Wife One, born about 1890');
    expect(partnerName({ personId: 'u', sex: 'unknown', untrusted: { nameAsWritten: null } }, person, coParents)).toBe('Co-parent with Eleuterio Alagon: Unnamed person');
  });

  it('names both people where a box rests on a possible match', () => {
    const [child, parent] = family;
    const match = throughMatch('q', 'Eleuterio Ramasola');
    expect(ancestorName({ ...parent, throughMatch: match }, child)).toBe(
      'Father of Eleuterio Ramasola, possibly the same person as Eleuterio Alagon: Antonio Alagon, born about 1891',
    );
    const wife = { personId: 'w1', sex: 'female', untrusted: { nameAsWritten: 'Test Wife One' } };
    const own: DescentFamilyView = { ...spouseCouple, coParents: [wife], children: [] };
    expect(descendantName(wife, child, own)).toBe('Child of Eleuterio Alagon: Test Wife One');
    expect(descendantName(wife, child, { ...own, throughMatch: match })).toBe('Child of Eleuterio Ramasola, possibly the same person as Eleuterio Alagon: Test Wife One');
    expect(partnerName(wife, child, { ...own, throughMatch: match })).toBe('Spouse of Eleuterio Ramasola, possibly the same person as Eleuterio Alagon: Test Wife One');
    expect(partnerRelation(child, { kind: 'coParents', coParents: [wife], children: [], throughMatch: match })).toBe(
      'Co-parent with Eleuterio Ramasola, possibly the same person as Eleuterio Alagon',
    );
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
    expect(lifeLine({ ...family[1], birthPlace: { name: 'Maribojoc' } })).toBe('Born about 1891 · Maribojoc');
    expect(lifeLine(family[1])).toBe('Born about 1891');
    expect(lifeLine({ ...family[2], birthPlace: { name: 'Maribojoc' } })).toBe('Born in Maribojoc');
    expect(lifeLine(family[2])).toBeNull();
    const diedIn1950 = { ...family[2], life: { birth: null, death: year('1950-01-01') }, birthPlace: { name: 'Maribojoc' } };
    expect(lifeLine(diedIn1950)).toBe('Born in Maribojoc · Died 1950');
    expect(lifeLine({ ...diedIn1950, birthPlace: null })).toBe('Died 1950');
    expect(lifeLine({ ...diedIn1950, life: { birth: year('1891-01-01'), death: year('1950-01-01') } })).toBe('1891 – 1950 · Maribojoc');
  });
});

describe("the card about a person", () => {
  const fact = (type: string, extra: Partial<FactView> = {}, value: string | null = null): FactView => ({
    id: type, type, kind: 'event', untrusted: { value, notes: null }, participants: [], order: 0, unsourced: false, citations: [], ...extra,
  });
  const person = (extra: Partial<PersonView>): PersonView => ({
    id: 'p', sex: 'male', untrusted: { notes: null }, lifeStatus: null, version: 1, names: [], facts: [], relationships: [], externalIds: [], namedIn: [], photo: null, couples: [], associations: [], possibleMatches: [], masked: false, ...extra,
  });
  const place = (name: string) => ({ id: name, untrusted: { name } });

  it('gives the birth and the death in full, with what is known of each', () => {
    const date: DateView = { normalized: '14 May 1912', sortDate: '1912-05-14', qualifier: 'exact', calendar: 'gregorian' };
    expect(cardLifeLines(person({ facts: [fact('birth', { date, place: place('Ashmere') }), fact('death', { place: place('Calderwick') })] }))).toEqual(['Born 14 May 1912 in Ashmere', 'Died in Calderwick']);
    expect(cardLifeLines(person({ facts: [fact('birth')] }))).toEqual([]);
    const childs = fact('birth', { date, participants: [{ personId: 'p', role: 'parent', sex: 'male', untrusted: { roleAsWritten: null, nameAsWritten: null } }] });
    expect(cardLifeLines(person({ facts: [childs] }))).toEqual([]);
  });

  it('lists each occupation once', () => {
    expect(cardOccupations(person({ facts: [fact('occupation', {}, 'Wheelwright'), fact('occupation', {}, 'Farmer'), fact('occupation', {}, 'Wheelwright'), fact('occupation')] }))).toBe('Wheelwright, Farmer');
    const asParent = fact('occupation', { kind: 'state', participants: [{ personId: 'p', role: 'parent', sex: 'male', untrusted: { roleAsWritten: null, nameAsWritten: null } }] }, 'labrador');
    expect(cardOccupations(person({ facts: [asParent] }))).toBe('labrador');
    expect(cardOccupations(person({}))).toBeNull();
  });

  it('lists each military service once, apart by semicolons', () => {
    const service = (texts: FactDetails = {}): FactView => fact('military_service', { kind: 'state', untrusted: { value: null, notes: null, ...texts } });
    const first = service({ militaryForce: 'Luzon Guerrilla Army Forces', unit: 'Squadron 203', rank: 'Private' });
    const second = service({ militaryForce: null, unit: 'H Company', rank: 'Corporal' });
    expect(cardMilitaryService(person({ facts: [first, second, first, service()] }))).toBe('Private, Squadron 203, Luzon Guerrilla Army Forces; Corporal, H Company');
    expect(cardMilitaryService(person({ facts: [service()] }))).toBe('Military service');
    const farmer = fact('occupation', {}, 'Farmer');
    expect(cardMilitaryService(person({ facts: [farmer] }))).toBeNull();
    expect(cardOccupations(person({ facts: [first, farmer] }))).toBe('Farmer');
  });
});

describe('whom the person on the card may be', () => {
  it('names the other person of each open match', () => {
    const match = (id: string, name: string, status: string | null = null) => possibleMatchView(id, { personId: id, sex: 'male', untrusted: { nameAsWritten: name } }, { status });
    const withMatches = (...possibleMatches: PossibleMatchView[]) => personView('p', 'Juan Santos', { possibleMatches });
    expect(cardPossibleMatches(withMatches(match('a', 'Juan Cruz'), match('b', 'Juan Lim', 'disproven')))).toBe('Possibly the same person as Juan Cruz');
    expect(cardPossibleMatches(withMatches(match('a', 'Juan Cruz'), match('b', 'Juan Lim')))).toBe('Possibly the same person as Juan Cruz and Juan Lim');
    expect(cardPossibleMatches(withMatches(match('b', 'Juan Lim', 'disproven')))).toBeNull();
  });
});

describe('a sibling', () => {
  it('is named by whose sibling they are, with their life years', () => {
    expect(siblingRelation(family[1])).toBe('Sibling of Antonio Alagon');
    expect(siblingName(family[0], family[1])).toBe('Sibling of Antonio Alagon: Eleuterio Alagon, born 1917');
    expect(siblingName(family[2], family[1])).toBe('Sibling of Antonio Alagon: Aleja Ramasola');
  });
});
