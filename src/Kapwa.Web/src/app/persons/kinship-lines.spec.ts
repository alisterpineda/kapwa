import { joinedList } from '../core/labels';
import { KinshipConnectionView, KinshipLinkView, KinshipStepView, KinshipView, TreePersonView } from '../core/models';
import { PathLink, PathRow, kinLine, kinReason, kinTitle, layPath, pathStops, wayLabels } from './kinship-lines';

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

function person(personId: string): TreePersonView {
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
function related(personId: string, otherPersonId: string, connection: Partial<KinshipConnectionView>): [KinshipView, KinshipConnectionView] {
  const full: KinshipConnectionView = { kin: '', ancestorIds: [], toPerson: [], toOther: [], couple: null, kinOf: {}, shared: null, ...connection };
  return [{ personId, otherPersonId, people: Object.keys(people).map(person), connections: [full], couples: [], more: 0 }, full];
}

const path = (...of: Parameters<typeof related>) => layPath(...related(...of));

/** The words of a link's marks, one that warns with an exclamation mark. */
const marks = (link: PathLink) => link.marks.map((m) => m.text + (m.kind === 'challenged' ? '!' : ''));
/** Each row as the word and its marks, then whom it leads to. */
const read = (rows: PathRow[]) => rows.map((r) => [[r.word, ...marks(r)].join(' · '), r.person.personId]);

/** Nora's great-uncle's wife is Mabel: Rose and Arthur are children of Edmund and Clara. */
const greatUnclesWife: Partial<KinshipConnectionView> = {
  kin: "great-uncle's wife",
  ancestorIds: ['edmund', 'clara'],
  toPerson: [
    step('rose', link('edmund'), link('clara')),
    step('anne', link('rose')),
    step('nora', link('anne', { unsourced: true })),
  ],
  toOther: [step('arthur', link('edmund'), link('clara'))],
  couple: { side: 'other', partnerPersonId: 'arthur', relation: 'spouse', ended: false, unsourced: false, children: [] },
  kinOf: { edmund: 'great-grandfather', clara: 'great-grandmother', rose: 'grandmother', anne: 'mother', arthur: 'great-uncle' },
};

/** Nora and Mabel, who are the parents of Tom. */
const coParents: Partial<KinshipConnectionView> = {
  ancestorIds: ['mabel'],
  couple: {
    side: 'person',
    partnerPersonId: 'mabel',
    relation: 'co_parent',
    ended: false,
    unsourced: false,
    children: [step('tom', link('mabel', { unsourced: true }), link('nora', { relationshipType: 'adopted' }))],
  },
  kinOf: { tom: 'adopted son' },
};

/** Nora's great-uncle Arthur and Mabel, who are the parents of Tom. */
const greatUnclesCoParent: Partial<KinshipConnectionView> = {
  ...greatUnclesWife,
  couple: { side: 'other', partnerPersonId: 'arthur', relation: 'co_parent', ended: false, unsourced: false, children: [step('tom', link('arthur'), link('mabel', { unsourced: true }))] },
};

/** `coParents`, with Rose as their younger child. */
const coParentsOfTwo: Partial<KinshipConnectionView> = {
  ...coParents,
  couple: { ...coParents.couple!, children: [...coParents.couple!.children, step('rose', link('mabel'), link('nora'))] },
};

describe('layPath', () => {
  it('lays a path out from the shared ancestors down to the two people', () => {
    const { top, toPerson, toOther } = path('nora', 'mabel', greatUnclesWife);

    expect(top.map((p) => p.personId)).toEqual(['edmund', 'clara']);
    expect(read(toPerson)).toEqual([
      ['daughter', 'rose'],
      ['daughter', 'anne'],
      ['daughter', 'nora'],
    ]);
    expect(toPerson.map((r) => [r.dashed, r.challenged])).toEqual([
      [false, false],
      [false, false],
      [false, false],
    ]);
    expect(read(toOther)).toEqual([
      ['son', 'arthur'],
      ['wife', 'mabel'],
    ]);
  });

  it('names the parent a mark holds for when it holds for only one of them', () => {
    const { toPerson, toOther } = path('nora', 'mabel', {
      ancestorIds: ['edmund', 'clara'],
      toPerson: [step('arthur', link('edmund'), link('clara', { status: 'challenged', relationshipType: 'adopted' }))],
      toOther: [step('rose', link('edmund', { status: 'challenged', unsourced: true }), link('clara', { status: 'challenged', unsourced: true }))],
    });

    expect(read(toPerson)).toEqual([['son · Adopted (Clara Whitlock) · Challenged (Clara Whitlock)!', 'arthur']]);
    expect([toPerson[0].dashed, toPerson[0].challenged]).toEqual([true, true]);
    expect(read(toOther)).toEqual([['daughter · Challenged!', 'rose']]);
    expect([toOther[0].dashed, toOther[0].challenged]).toEqual([true, true]);
  });

  it('puts two co-parents on top, with a row for each child they share', () => {
    const { top, children } = path('nora', 'mabel', coParentsOfTwo);

    expect(top.map((p) => p.personId)).toEqual(['nora', 'mabel']);
    expect(read(children)).toEqual([
      ['son · Adopted (Nora Ellis)', 'tom'],
      ['daughter', 'rose'],
    ]);
    expect(children.map((r) => r.dashed)).toEqual([true, false]);
    expect(path('nora', 'mabel', greatUnclesWife).children).toEqual([]);
  });

  it('joins a co-parent further down to the other as a spouse', () => {
    const { toOther, children } = path('nora', 'mabel', greatUnclesCoParent);

    expect(read(toOther)).toEqual([
      ['son', 'arthur'],
      ['co-parent', 'mabel'],
    ]);
    expect(children).toEqual([]);
  });

  it('marks an ended couple as former', () => {
    const { toPerson } = path('nora', 'arthur', {
      ancestorIds: ['arthur'],
      couple: { side: 'person', partnerPersonId: 'arthur', relation: 'spouse', ended: true, unsourced: true, children: [] },
    });

    expect(read(toPerson)).toEqual([['former wife', 'nora']]);
    expect(toPerson[0].above).toBe('former husband');
  });
});

describe('kinTitle', () => {
  const title = (...connections: Partial<KinshipConnectionView>[]) => {
    const views = connections.map((connection) => related('nora', 'mabel', connection));
    const { start, kin } = kinTitle({ ...views[0][0], connections: views.map(([, connection]) => connection) });
    return `${start} ${joinedList(kin)}`;
  };

  it.each<[string, Partial<KinshipConnectionView>[], string]>([
    ['what the other is to the person', [greatUnclesWife], "Mabel Whitlock is Nora Ellis's great-uncle's wife"],
    ['both of two ways', [greatUnclesWife, { kin: 'second cousin' }], "Mabel Whitlock is Nora Ellis's great-uncle's wife and second cousin"],
    ['one word once', [{ kin: 'aunt' }, { kin: 'aunt' }], "Mabel Whitlock is Nora Ellis's aunt"],
    ['the closest two of more', [{ kin: 'aunt' }, { kin: 'cousin' }, { kin: 'third cousin' }], "Mabel Whitlock is Nora Ellis's aunt and cousin"],
    ['whose parents two co-parents are', [{ ...coParents, kin: 'co-parent' }], "Nora Ellis and Mabel Whitlock are Tom Ellis's parents"],
    ['how many children they share', [{ ...coParentsOfTwo, kin: 'co-parent' }], 'Nora Ellis and Mabel Whitlock have 2 children together'],
    ['co-parent beside another way', [{ ...coParents, kin: 'co-parent' }, { kin: 'cousin' }], "Mabel Whitlock is Nora Ellis's co-parent and cousin"],
  ])('says %s', (_, connections, expected) => {
    expect(title(...connections)).toBe(expected);
  });
});

describe('pathStops', () => {
  const walk = (...of: Parameters<typeof related>) =>
    pathStops(path(...of)).map((s) => [s.people.map((p) => p.personId).join(s.couple ? ` ${[s.couple.text, ...marks(s.couple)].join(' · ')} ` : '+'), s.next ? [s.next.text, ...marks(s.next)].join(' · ') : null]);

  it('walks up from the person and down to the other, each link read in the direction walked', () => {
    expect(walk('nora', 'mabel', greatUnclesWife)).toEqual([
      ['nora', 'daughter of'],
      ['anne', 'daughter of'],
      ['rose', 'daughter of'],
      ['edmund+clara', 'parents of'],
      ['arthur husband of mabel', null],
    ]);
  });

  it('makes one stop of a couple, whichever of the two compared is in it', () => {
    const couple = { side: 'person' as const, partnerPersonId: 'arthur', relation: 'spouse' as const, ended: true, unsourced: true, children: [] };

    expect(walk('nora', 'arthur', { ancestorIds: ['arthur'], couple })).toEqual([['nora former wife of arthur', null]]);
    expect(walk('nora', 'edmund', { ancestorIds: ['edmund'], toPerson: [step('arthur', link('edmund'))], couple })).toEqual([
      ['nora former wife of arthur', 'son of'],
      ['edmund', null],
    ]);
  });

  it('walks from one co-parent to the other through the children they share', () => {
    expect(walk('nora', 'mabel', coParents)).toEqual([
      ['nora', 'mother of · Adopted'],
      ['tom', 'son of'],
      ['mabel', null],
    ]);
    expect(walk('nora', 'mabel', coParentsOfTwo)).toEqual([
      ['nora', 'mother of · Adopted (Tom Ellis)'],
      ['tom+rose', 'children of'],
      ['mabel', null],
    ]);
  });

  it('walks through a child to a co-parent further on, from either end', () => {
    expect(walk('nora', 'mabel', greatUnclesCoParent).slice(-3)).toEqual([
      ['arthur', 'father of'],
      ['tom', 'son of'],
      ['mabel', null],
    ]);
    const back: Partial<KinshipConnectionView> = {
      ancestorIds: ['edmund'],
      toPerson: [step('arthur', link('edmund'))],
      couple: { ...greatUnclesCoParent.couple!, side: 'person' },
    };
    expect(walk('mabel', 'edmund', back)).toEqual([
      ['mabel', 'mother of'],
      ['tom', 'son of'],
      ['arthur', 'son of'],
      ['edmund', null],
    ]);
  });
});

describe('kinReason', () => {
  const reason = (...of: Parameters<typeof related>) => kinReason(...related(...of));

  it.each<[string, Partial<KinshipConnectionView>, string | null]>([
    [
      'shared ancestors as far from both',
      { ancestorIds: ['edmund', 'clara'], shared: { toPerson: 'grandparents', toOther: 'grandparents' } },
      'They share grandparents: Edmund Whitlock and Clara Whitlock.',
    ],
    ['one of them', { ancestorIds: ['clara'], shared: { toPerson: 'parent', toOther: 'parent' } }, 'They share a parent: Clara Whitlock.'],
    [
      'shared ancestors nearer to one',
      { ancestorIds: ['edmund', 'clara'], shared: { toPerson: 'grandparents', toOther: 'parents' } },
      "Edmund Whitlock and Clara Whitlock are Nora Ellis's grandparents and Mabel Whitlock's parents.",
    ],
    [
      'one nearer to one',
      { ancestorIds: ['clara'], shared: { toPerson: 'grandparent', toOther: 'parent' } },
      "Clara Whitlock is Nora Ellis's grandparent and Mabel Whitlock's parent.",
    ],
    ['a couple', greatUnclesWife, "Through Arthur Whitlock, Nora Ellis's great-uncle."],
    ['a child of both', coParents, null],
    [
      'a couple of the two',
      { ancestorIds: ['mabel'], couple: { side: 'person', partnerPersonId: 'mabel', relation: 'partner', ended: false, unsourced: false, children: [] } },
      null,
    ],
    ['a parent', { ancestorIds: ['mabel'], toPerson: [step('nora', link('mabel'))] }, null],
    [
      'a grandparent',
      { ancestorIds: ['mabel'], toPerson: [step('anne', link('mabel')), step('nora', link('anne'))], kinOf: { anne: 'mother' } },
      "Through Anne Ellis, Nora Ellis's mother.",
    ],
    [
      'a great-grandparent',
      { ancestorIds: ['mabel'], toPerson: [step('rose', link('mabel')), step('anne', link('rose')), step('nora', link('anne'))] },
      'They are 3 generations apart.',
    ],
  ])('says why for %s', (_, connection, expected) => {
    expect(reason('nora', 'mabel', connection)).toBe(expected);
  });
});

describe('kinLine and wayLabels', () => {
  it('says what each person is to the first, who gets no word', () => {
    const [view, connection] = related('nora', 'mabel', greatUnclesWife);
    const line = (personId: string) => kinLine(view, view.people.find((p) => p.personId === personId)!, connection).kin;

    expect(['nora', 'arthur', 'mabel'].map(line)).toEqual([null, 'Great-uncle', "Great-uncle's wife"]);
  });

  it.each<[string, Partial<KinshipConnectionView>, string | null]>([
    ['the ancestors', greatUnclesWife, 'through Edmund Whitlock and Clara Whitlock'],
    ['the first person down', { ancestorIds: ['nora'], toOther: [step('rose', link('nora')), step('mabel', link('rose'))] }, 'through Rose Whitlock'],
    ['the children', coParentsOfTwo, 'through Tom Ellis and Rose Whitlock'],
    ['nobody', { ancestorIds: ['nora'], toOther: [step('mabel', link('nora'))] }, null],
  ])('tells a way by %s it runs through', (_, connection, through) => {
    expect(wayLabels(related('nora', 'mabel', { ...connection, kin: 'aunt' })[0])).toEqual([{ kin: 'Aunt', through }]);
  });

  it('tells two ways to the same ancestors apart by who is on each alone', () => {
    const toOther = [step('mabel', link('edmund'))];
    const connections = [
      { kin: 'cousin', ancestorIds: ['edmund'], toPerson: [step('rose', link('edmund')), step('nora', link('rose'))], toOther },
      { kin: 'cousin', ancestorIds: ['edmund'], toPerson: [step('arthur', link('edmund')), step('nora', link('arthur'))], toOther },
      { kin: 'cousin', ancestorIds: ['clara'], toPerson: [step('nora', link('clara'))], toOther },
    ].map((connection) => related('nora', 'mabel', connection));
    const labels = wayLabels({ ...connections[0][0], connections: connections.map(([, connection]) => connection) });

    expect(labels.map((l) => l.through)).toEqual([
      'through Rose Whitlock, to Edmund Whitlock',
      'through Arthur Whitlock, to Edmund Whitlock',
      'through Clara Whitlock',
    ]);
  });
});
