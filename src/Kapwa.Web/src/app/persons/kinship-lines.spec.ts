import { joinedList } from '../core/labels';
import { KinshipConnectionView, KinshipLinkView, KinshipStepView, KinshipView, TreePersonView } from '../core/models';
import { PathLink, PathRow, kinLine, kinReason, kinTitle, layPath, matchReason, pathStops, wayLabels } from './kinship-lines';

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
  return { relationshipId: `r-${parentPersonId}`, parentPersonId, relationshipType: 'birth', status: null, unsourced: false, possibleMatchIds: [], ...more };
}

function step(personId: string, ...links: KinshipLinkView[]): KinshipStepView {
  return { personId, links };
}

/** The view of one connection between `personId` and `otherPersonId`, and the connection. */
function related(personId: string, otherPersonId: string, connection: Partial<KinshipConnectionView>): [KinshipView, KinshipConnectionView] {
  const full: KinshipConnectionView = { kin: '', ancestorIds: [], toPerson: [], toOther: [], couple: null, kinOf: {}, shared: null, possibleMatchIds: [], alternativeMatchIds: [], ...connection };
  return [{ personId, otherPersonId, people: Object.keys(people).map(person), connections: [full], couples: [], possibleMatches: [], more: 0 }, full];
}

const path = (...of: Parameters<typeof related>) => layPath(...related(...of));

/** The words of a link's marks, one that warns with an exclamation mark. */
const marks = (link: PathLink) => link.marks.map((m) => m.text + (m.kind === 'challenged' ? '!' : m.kind === 'possible' ? '?' : ''));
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
  couple: { side: 'other', partnerPersonId: 'arthur', relation: 'spouse', ended: false, unsourced: false, children: [], possibleMatchIds: [] },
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
    possibleMatchIds: [],
  },
  kinOf: { tom: 'adopted son' },
};

/** Nora's great-uncle Arthur and Mabel, who are the parents of Tom. */
const greatUnclesCoParent: Partial<KinshipConnectionView> = {
  ...greatUnclesWife,
  couple: { side: 'other', partnerPersonId: 'arthur', relation: 'co_parent', ended: false, unsourced: false, children: [step('tom', link('arthur'), link('mabel', { unsourced: true }))], possibleMatchIds: [] },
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
      couple: { side: 'person', partnerPersonId: 'arthur', relation: 'spouse', ended: true, unsourced: true, children: [], possibleMatchIds: [] },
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
    const couple = { side: 'person' as const, partnerPersonId: 'arthur', relation: 'spouse' as const, ended: true, unsourced: true, children: [], possibleMatchIds: [] };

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
      { ancestorIds: ['mabel'], couple: { side: 'person', partnerPersonId: 'mabel', relation: 'partner', ended: false, unsourced: false, children: [], possibleMatchIds: [] } },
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

describe('a way that rests on a possible match', () => {
  /** Anne may be Rose, who is Mabel's daughter, so Nora may be Mabel's granddaughter. */
  const throughRose: Partial<KinshipConnectionView> = {
    kin: 'grandmother',
    ancestorIds: ['mabel'],
    toPerson: [step('anne', link('mabel', { possibleMatchIds: ['m1'] })), step('nora', link('anne'))],
    kinOf: { anne: 'mother' },
    possibleMatchIds: ['m1'],
  };
  const possibleMatches = [
    { possibleMatchId: 'm1', personId: 'anne', otherPersonId: 'rose' },
    { possibleMatchId: 'm2', personId: 'tom', otherPersonId: 'arthur' },
    { possibleMatchId: 'm3', personId: 'edmund', otherPersonId: 'clara' },
  ];
  const viewWith = (...connections: Partial<KinshipConnectionView>[]): KinshipView => ({
    ...related('nora', 'mabel', {})[0],
    connections: connections.map((connection) => related('nora', 'mabel', connection)[1]),
    possibleMatches,
  });
  const byRecord: Partial<KinshipConnectionView> = { kin: 'second cousin', kinOf: { edmund: 'great-grandfather' } };

  it('says possibly for a way that rests on a match and for who is beyond it, and words the title by the others', () => {
    const view = viewWith(byRecord, throughRose);
    const [settled, possible] = view.connections;
    const line = (personId: string, connection?: KinshipConnectionView) => kinLine(view, person(personId), connection).kin;

    expect(wayLabels(view).map((l) => l.kin)).toEqual(['Second cousin', 'Possibly grandmother']);
    expect([line('mabel'), line('mabel', possible), line('anne'), line('edmund'), line('nora')]).toEqual([
      'Second cousin',
      'Possibly grandmother',
      'Mother',
      'Great-grandfather',
      null,
    ]);
    expect(kinTitle(view)).toEqual({ start: "Mabel Whitlock is Nora Ellis's", kin: ['second cousin'] });
    expect(kinTitle(viewWith(throughRose))).toEqual({ start: "Mabel Whitlock is possibly Nora Ellis's", kin: ['grandmother'] });
    expect(matchReason(view, settled)).toBeNull();
    expect(matchReason(view, possible)).toBe('Only if Anne Ellis and Rose Whitlock are the same person, which is not settled.');
    expect(matchReason(view, { ...possible, possibleMatchIds: ['m1', 'm2'] })).toBe(
      'Only if Anne Ellis and Rose Whitlock are the same person and Tom Ellis and Arthur Whitlock are the same person, which is not settled.',
    );
    expect(matchReason(view, { ...possible, possibleMatchIds: ['m1', 'm2'], alternativeMatchIds: ['m1', 'm2'] })).toBe(
      'Only if the people of at least one of these pairs are the same person, which is not settled: Anne Ellis and Rose Whitlock; Tom Ellis and Arthur Whitlock.',
    );
    expect(matchReason(view, { ...possible, possibleMatchIds: ['m1', 'm2', 'm3'], alternativeMatchIds: ['m2', 'm3'] })).toBe(
      'Only if Anne Ellis and Rose Whitlock are the same person, and so are the people of at least one of these pairs, which is not settled: Tom Ellis and Arthur Whitlock; Edmund Whitlock and Clara Whitlock.',
    );
  });

  /** Who reads "Possibly" on a connection, of everyone it says something of. */
  const doubtful = (connection: Partial<KinshipConnectionView>, personId = 'nora', otherPersonId = 'mabel') => {
    const [view, full] = related(personId, otherPersonId, { ...connection, possibleMatchIds: ['m1'] });
    return view.people
      .filter((p) => kinLine(view, p, full).kin?.startsWith('Possibly'))
      .map((p) => p.personId)
      .sort();
  };
  const possible = { possibleMatchIds: ['m1'] };
  const everyone = { edmund: 'grandfather', clara: 'grandmother', rose: 'aunt', arthur: 'husband', anne: 'mother', tom: 'son' };

  it('says possibly of those beyond the match alone, whichever side it is on', () => {
    // Anne is Nora's mother and Edmund Anne's father by record; Clara is her mother by the match.
    const toPerson = [step('anne', link('edmund'), link('clara', possible)), step('nora', link('anne'))];
    const way = { kin: 'first cousin', ancestorIds: ['edmund', 'clara'], toPerson, toOther: [step('rose', link('edmund'), link('clara')), step('mabel', link('rose'))], kinOf: everyone };
    expect(doubtful(way)).toEqual(['clara', 'mabel', 'rose']);

    // Only the link from Rose to her child rests on it.
    const settled = [step('anne', link('edmund')), step('nora', link('anne'))];
    expect(doubtful({ ...way, ancestorIds: ['edmund'], toPerson: settled, toOther: [step('rose', link('edmund')), step('mabel', link('rose', possible))] })).toEqual(['mabel']);
    expect(doubtful({ ...way, ancestorIds: ['edmund'], toPerson: settled, toOther: [step('rose', link('edmund', possible)), step('mabel', link('rose'))] })).toEqual(['mabel', 'rose']);

    // A direct line down from Nora.
    expect(doubtful({ kin: 'granddaughter', ancestorIds: ['nora'], toOther: [step('tom', link('nora')), step('mabel', link('tom', possible))], kinOf: everyone })).toEqual(['mabel']);
  });

  it('says possibly of those beyond a couple or a shared child that rests on the match', () => {
    const couple = { side: 'person' as const, partnerPersonId: 'arthur', relation: 'spouse' as const, ended: false, unsourced: false, children: [], possibleMatchIds: [] };
    const inLaw = { kin: 'mother-in-law', ancestorIds: ['mabel'], toPerson: [step('arthur', link('mabel', possible))], kinOf: everyone };
    expect(doubtful({ ...inLaw, couple })).toEqual(['mabel']);
    expect(doubtful({ ...inLaw, toPerson: [step('arthur', link('mabel'))], couple: { ...couple, ...possible } })).toEqual(['arthur', 'mabel']);

    const shared = (...children: KinshipStepView[]) => ({ ...inLaw, couple: { ...couple, relation: 'co_parent' as const, children } });
    expect(doubtful(shared(step('tom', link('nora'), link('arthur'))))).toEqual(['mabel']);
    expect(doubtful(shared(step('tom', link('nora'), link('arthur', possible))))).toEqual(['arthur', 'mabel']);
    expect(doubtful(shared(step('tom', link('nora', possible), link('arthur'))))).toEqual(['arthur', 'mabel', 'tom']);
    // Rose is a child of both by record.
    expect(doubtful(shared(step('tom', link('nora'), link('arthur', possible)), step('rose', link('nora'), link('arthur'))))).toEqual(['mabel']);

    // The couple at the other end, whose child is Nora's relative through Arthur.
    const atOther = { kin: 'co-parent', ancestorIds: ['edmund'], toPerson: [step('nora', link('edmund'))], toOther: [step('arthur', link('edmund'))], kinOf: everyone };
    const child = (...links: KinshipLinkView[]) => ({ ...couple, side: 'other' as const, relation: 'co_parent' as const, children: [step('tom', ...links)] });
    expect(doubtful({ ...atOther, couple: child(link('arthur'), link('mabel', possible)) })).toEqual(['mabel']);
    expect(doubtful({ ...atOther, couple: child(link('arthur', possible), link('mabel')) })).toEqual(['mabel', 'tom']);
  });

  it('words the title of two people who may have children together', () => {
    const possible = { possibleMatchIds: ['m1'] };
    expect(kinTitle(viewWith({ ...coParents, ...possible }))).toEqual({ start: 'Nora Ellis and Mabel Whitlock are possibly Tom Ellis\'s', kin: ['parents'] });
    expect(kinTitle(viewWith({ ...coParentsOfTwo, ...possible }))).toEqual({
      start: 'Nora Ellis and Mabel Whitlock possibly have',
      kin: ['2 children together'],
    });
    // A co-parent by record keeps their own words beside a way that rests on a match.
    expect(kinTitle(viewWith(coParents, throughRose))).toEqual({ start: "Nora Ellis and Mabel Whitlock are Tom Ellis's", kin: ['parents'] });
  });

  it('marks and dashes the link that names the other person of the match', () => {
    const { toPerson } = layPath(viewWith(throughRose), viewWith(throughRose).connections[0]);

    expect(read(toPerson)).toEqual([
      ['daughter · Possible match?', 'anne'],
      ['daughter', 'nora'],
    ]);
    expect(toPerson.map((r) => [r.dashed, r.challenged])).toEqual([
      [true, false],
      [false, false],
    ]);
  });
});
