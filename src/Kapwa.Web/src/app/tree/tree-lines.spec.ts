import { describe, expect, it } from 'vitest';
import { CoupleMarkView, DateView, DescentFamilyView, FactView, PedigreeSlotView, PersonView, RelatedPersonView, RelationshipView } from '../core/models';
import { addActionsFor, ancestorName, cardFamily, cardLifeLines, cardOccupations, descendantName, lifeLine, partnerName, partnerRelation, siblingName, siblingRelation } from './tree-lines';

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
    expect(descendantName(root, father)).toBe('Child of Antonio Alagon: Eleuterio Alagon, born 1917');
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
  const related = (personId: string, birth?: string): RelatedPersonView => ({ personId, sex: 'male', untrusted: { nameAsWritten: personId }, life: birth ? { birth: year(birth), death: null } : null });
  const tie = (role: string, otherPerson: RelatedPersonView, extra: Partial<RelationshipView> = {}): RelationshipView => ({
    id: `${role}-${otherPerson.personId}`, relationshipType: 'birth', status: null, role, otherPerson, coParents: [], untrusted: { notes: null }, order: 0, unsourced: false, citations: [], ...extra,
  });
  const fact = (type: string, extra: Partial<FactView> = {}, value: string | null = null): FactView => ({
    id: type, type, kind: 'event', untrusted: { value, notes: null }, participants: [], order: 0, unsourced: false, citations: [], ...extra,
  });
  const person = (extra: Partial<PersonView>): PersonView => ({
    id: 'p', sex: 'male', untrusted: { notes: null }, lifeStatus: null, version: 1, names: [], facts: [], relationships: [], externalIds: [], namedIn: [], photo: null, couples: [], associations: [], ...extra,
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

  it('lists the closest family, leaving out disproven ties and empty rows', () => {
    const rows = cardFamily(
      person({
        relationships: [
          tie('child', related('father', '1854-01-01')),
          tie('child', related('stepmother'), { relationshipType: 'step' }),
          tie('child', related('wrong'), { status: 'disproven' }),
          tie('parent', related('undated'), { coParents: [related('wife')] }),
          tie('parent', related('younger', '1914-01-01'), { coParents: [related('other')], status: 'challenged' }),
          tie('parent', related('elder', '1912-01-01'), { coParents: [related('other')] }),
          tie('parent', related('elder', '1912-01-01'), { relationshipType: 'adopted' }),
        ],
        couples: [{ person: related('wife'), relation: 'spouse', marks: [{ factId: 'm', type: 'marriage', date: year('1910-04-09'), untrusted: { kind: null } }], factIds: ['m'] }],
      }),
    );
    expect(rows.map((r) => [r.label, r.relatives.map((x) => [x.person.personId, x.meta]), r.more])).toEqual([
      ['Parents', [['father', 'b. 1854'], ['stepmother', 'step']], 0],
      ['Spouse', [['wife', 'm. 1910']], 0],
      ['Co-parent', [['other', null]], 0],
      ['Children', [['elder', 'b. 1912'], ['younger', 'b. 1914 · challenged'], ['undated', null]], 0],
    ]);
    expect(cardFamily(person({}))).toEqual([]);
  });

  it('lists someone married again after a divorce once, with the marks of both couples', () => {
    const mark = (type: string, date: string) => ({ factId: `${type}-${date}`, type, date: year(date), untrusted: { kind: null } });
    const couple = (...marks: ReturnType<typeof mark>[]) => ({ person: related('ana'), relation: 'spouse' as const, marks, factIds: marks.map((m) => m.factId) });
    const [row] = cardFamily(person({ couples: [couple(mark('marriage', '1914-01-01'), mark('divorce', '1930-01-01')), couple(mark('marriage', '1935-01-01'))] }));
    expect(row).toEqual({ label: 'Spouse', relatives: [{ person: related('ana'), meta: 'm. 1914 · div. 1930 · m. 1935' }], more: 0 });
  });

  it('counts the children past the fourth, unless there is only one', () => {
    const children = (n: number) => cardFamily(person({ relationships: Array.from({ length: n }, (_, i) => tie('parent', related(`c${i}`))) }))[0];
    expect([children(5).relatives.length, children(5).more]).toEqual([5, 0]);
    expect([children(7).relatives.length, children(7).more]).toEqual([4, 3]);
  });
});

describe('a sibling', () => {
  it('is named by whose sibling they are, with their life years', () => {
    expect(siblingRelation(family[1])).toBe('Sibling of Antonio Alagon');
    expect(siblingName(family[0], family[1])).toBe('Sibling of Antonio Alagon: Eleuterio Alagon, born 1917');
    expect(siblingName(family[2], family[1])).toBe('Sibling of Antonio Alagon: Aleja Ramasola');
  });
});
