import { AssociationView, FactView, PersonMergePreview, PersonView, RelationshipView } from '../core/models';
import { associationView, personView, possibleMatchView, relationshipView } from '../testing/person';
import { mergeSummary, tieSentences } from './merge-lines';

const kept = { personId: 'p2', sex: 'female', untrusted: { nameAsWritten: 'Anna Weber' } };

function relationship(
  id: string,
  role: string,
  relationshipType = 'birth',
  status: string | null = null,
  notes: string | null = null,
): RelationshipView {
  return relationshipView(id, kept, { role, relationshipType, status, untrusted: { notes } });
}

function marriage(id: string, dated: boolean): FactView {
  return {
    id,
    type: 'marriage',
    kind: 'event',
    untrusted: { value: 'civil', notes: null },
    participants: [],
    date: dated ? { normalized: '1910-03-12', sortDate: '1910-03-12', qualifier: 'exact', calendar: 'gregorian' } : null,
    place: dated ? { id: 'pl1', untrusted: { name: 'Ulm' } } : null,
    order: 0,
    unsourced: true,
    citations: [],
  };
}

function association(id: string, role: string, side: 'held' | 'about'): AssociationView {
  return associationView(id, role, kept, { side });
}

function preview(
  overrides: Partial<PersonView> = {},
  removed: Partial<PersonMergePreview['removed']> = {},
  moved: Partial<PersonMergePreview['moved']> = {},
  combined: Partial<PersonMergePreview['combined']> = {},
): PersonMergePreview {
  return {
    person: personView('p1', 'Anna Keller', overrides),
    into: personView('p2', 'Anna Weber'),
    fingerprint: 'abc',
    differences: { sex: false, photo: false, name: false, notes: false, facts: [] },
    removed: { relationshipIds: [], factIds: [], associationIds: [], possibleMatchIds: [], ...removed },
    citationIdsNamingBoth: [],
    moved: { facts: 0, relationships: 0, associations: 0, possibleMatches: 0, names: 0, externalIds: 0, citations: 0, memos: 0, ...moved },
    combined: { facts: 0, relationships: 0, associations: 0, possibleMatches: 0, ...combined },
  };
}

describe('merge lines', () => {
  it('says what a merge removes, moves and combines', () => {
    const tied = preview(
      {
        relationships: [
          relationship('r1', 'parent'),
          relationship('r2', 'child', 'adopted'),
          relationship('r3', 'child', 'birth', 'disproven'),
          relationship('r4', 'child', 'adopted', 'disproven'),
          relationship('r5', 'parent', 'birth', null, 'Said by an aunt.'),
          relationship('kept', 'parent'),
        ],
        facts: [marriage('m1', true), marriage('m2', false)],
        associations: [
          association('a1', 'relative', 'held'),
          association('a2', 'employer', 'held'),
          association('a3', 'employer', 'about'),
          { ...association('a4', 'other', 'about'), untrusted: { sourceTitle: null, notes: 'Neighbours too.' } },
        ],
      },
      { relationshipIds: ['r1', 'r2', 'r3', 'r4', 'r5'], factIds: ['m1', 'm2'], associationIds: ['a1', 'a2', 'a3', 'a4'] },
    );
    expect(tieSentences(tied)).toEqual([
      'Will be removed: Anna Keller, parent of Anna Weber.',
      'Will be removed: Anna Keller, child of Anna Weber (adopted).',
      'Will be removed: Anna Keller, child of Anna Weber (disproven).',
      'Will be removed: Anna Keller, child of Anna Weber (adopted, disproven).',
      'Will be removed: Anna Keller, parent of Anna Weber. Notes: "Said by an aunt."',
      'Will be removed: marriage of Anna Keller and Anna Weber, 12 March 1910, Ulm.',
      'Will be removed: marriage of Anna Keller and Anna Weber.',
      'Will be removed: Anna Keller, relative of Anna Weber.',
      'Will be removed: Anna Keller, employer of Anna Weber.',
      'Will be removed: Anna Keller, employed by Anna Weber.',
      'Will be removed: Anna Keller, associated with Anna Weber. Notes: "Neighbours too."',
    ]);
    expect(tieSentences(preview())).toEqual([]);

    expect(mergeSummary(preview({}, {}, { facts: 6, relationships: 3, citations: 4 }, { facts: 2 }))).toBe(
      'Moves 6 facts, 3 relationships and 4 citations. Combines 2 repeated facts.',
    );
    expect(mergeSummary(preview({}, {}, { facts: 1 }))).toBe('Moves 1 fact.');
    expect(mergeSummary(preview({}, {}, {}, { facts: 1 }))).toBe('Combines 1 repeated fact.');
    expect(mergeSummary(preview({}, {}, { associations: 1, names: 2, externalIds: 1, memos: 2 }, { facts: 2, relationships: 1, associations: 1 }))).toBe(
      'Moves 1 association, 2 names, 1 external ID and 2 memos. Combines 2 repeated facts, 1 repeated relationship and 1 repeated association.',
    );
    expect(mergeSummary(preview())).toBe('Nothing moves.');
  });

  it('says what a merge does with possible matches', () => {
    const matched = (notes: string | null, removed = ['m1']) =>
      preview({ possibleMatches: [possibleMatchView('m1', kept, { untrusted: { notes } })] }, { possibleMatchIds: removed }, { possibleMatches: 2 }, { possibleMatches: 2 });
    expect(tieSentences(matched(null))).toEqual(['Will be removed: the note that Anna Keller and Anna Weber may be the same person.']);
    expect(tieSentences(matched('Same age.'))).toEqual([
      'Will be removed: the note that Anna Keller and Anna Weber may be the same person. Notes: "Same age."',
    ]);
    expect(tieSentences(matched(null, []))).toEqual([]);

    expect(mergeSummary(matched(null))).toBe('Moves 2 possible matches. Combines 2 repeated possible matches.');
    expect(mergeSummary(preview({}, {}, { associations: 2, possibleMatches: 1, names: 1 }, { associations: 1, possibleMatches: 1 }))).toBe(
      'Moves 2 associations, 1 possible match and 1 name. Combines 1 repeated association and 1 repeated possible match.',
    );
  });
});
