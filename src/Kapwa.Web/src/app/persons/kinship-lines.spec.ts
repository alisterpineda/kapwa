import { KinshipConnectionView, KinshipLinkView, KinshipStepView, KinshipView, RelatedPersonView } from '../core/models';
import { PathRow, pathColumns } from './kinship-lines';

const people: Record<string, [name: string, sex: string]> = {
  edmund: ['Edmund Whitlock', 'male'],
  clara: ['Clara Whitlock', 'female'],
  rose: ['Rose Whitlock', 'female'],
  arthur: ['Arthur Whitlock', 'male'],
  anne: ['Anne Ellis', 'female'],
  nora: ['Nora Ellis', 'female'],
  mabel: ['Mabel Whitlock', 'female'],
  tom: ['Tom Ellis', 'male'],
};

function person(personId: string): RelatedPersonView {
  const [name, sex] = people[personId];
  return { personId, sex, untrusted: { nameAsWritten: name }, life: null };
}

function link(parentPersonId: string, more: Partial<KinshipLinkView> = {}): KinshipLinkView {
  return { relationshipId: `r-${parentPersonId}`, parentPersonId, relationshipType: 'birth', status: null, unsourced: false, ...more };
}

function step(personId: string, ...links: KinshipLinkView[]): KinshipStepView {
  return { personId, links };
}

/** The view of one connection between `personId` and `otherPersonId`, and the connection. */
function path(personId: string, otherPersonId: string, connection: Partial<KinshipConnectionView>) {
  const full: KinshipConnectionView = { kin: '', ancestorIds: [], toPerson: [], toOther: [], couple: null, ...connection };
  const view: KinshipView = { personId, otherPersonId, people: Object.keys(people).map(person), connections: [full], more: 0 };
  return pathColumns(view, full);
}

/** Each row as the word, its marks and the Challenged badge, then whom it leads to. */
const read = (rows: PathRow[]) =>
  rows.map((r) => [[r.word, ...r.marks, ...(r.challenged ? [r.challenged] : [])].join(' · '), r.person.personId]);

describe('pathColumns', () => {
  it('lays a path out from the shared ancestors down to the two people', () => {
    const { top, columns } = path('nora', 'mabel', {
      ancestorIds: ['edmund', 'clara'],
      toPerson: [
        step('rose', link('edmund'), link('clara')),
        step('anne', link('rose')),
        step('nora', link('anne', { unsourced: true })),
      ],
      toOther: [step('arthur', link('edmund'), link('clara'))],
      couple: { side: 'other', partnerPersonId: 'arthur', relation: 'spouse', ended: false, unsourced: false, child: null },
    });

    expect(top.map((p) => p.personId)).toEqual(['edmund', 'clara']);
    expect(columns.map(read)).toEqual([
      [
        ['daughter', 'rose'],
        ['daughter', 'anne'],
        ['daughter · no citation', 'nora'],
      ],
      [
        ['son', 'arthur'],
        ['wife', 'mabel'],
      ],
    ]);
  });

  it('names the parent a mark holds for when it holds for only one of them', () => {
    const { columns } = path('nora', 'mabel', {
      ancestorIds: ['edmund', 'clara'],
      toPerson: [step('arthur', link('edmund'), link('clara', { status: 'challenged', relationshipType: 'adopted' }))],
      toOther: [step('rose', link('edmund', { status: 'challenged', unsourced: true }), link('clara', { status: 'challenged', unsourced: true }))],
    });

    expect(columns.map(read)).toEqual([
      [['son · adopted (Clara Whitlock) · Challenged (Clara Whitlock)', 'arthur']],
      [['daughter · no citation · Challenged', 'rose']],
    ]);
  });

  it('gives co-parents the row of their child and then their own', () => {
    const { top, columns } = path('nora', 'mabel', {
      ancestorIds: ['mabel'],
      couple: {
        side: 'person',
        partnerPersonId: 'mabel',
        relation: 'co_parent',
        ended: false,
        unsourced: false,
        child: step('tom', link('mabel', { unsourced: true }), link('nora', { relationshipType: 'adopted' })),
      },
    });

    expect(top.map((p) => p.personId)).toEqual(['mabel']);
    expect(columns.map(read)).toEqual([
      [
        ['son · no citation', 'tom'],
        ['mother · adopted', 'nora'],
      ],
    ]);
  });

  it('marks an ended couple as former, and one that nothing cites', () => {
    const { columns } = path('nora', 'arthur', {
      ancestorIds: ['arthur'],
      couple: { side: 'person', partnerPersonId: 'arthur', relation: 'spouse', ended: true, unsourced: true, child: null },
    });

    expect(columns.map(read)).toEqual([[['former wife · no citation', 'nora']]]);
  });
});
