import { KinshipConnectionView, KinshipCoupleView, KinshipStepView, KinshipView, TreePersonView } from '../core/models';
import { walk } from '../testing/line-path';
import { KinshipChart, layChart, noteHeight, widestNote } from './kinship-layout';

/** A step down to `personId` from these parents; `~` marks an adopted link, `!` a challenged one and `?` one by a possible match. */
function step(personId: string, ...parents: string[]): KinshipStepView {
  return {
    personId,
    links: parents.map((parent) => ({
      relationshipId: `${parent}-${personId}`,
      parentPersonId: parent.replace(/[~!?]/g, ''),
      relationshipType: parent.includes('~') ? 'adopted' : 'birth',
      status: parent.includes('!') ? 'challenged' : null,
      unsourced: false,
      possibleMatchIds: parent.includes('?') ? ['m1'] : [],
    })),
  };
}

const spouse = (side: 'person' | 'other', partnerPersonId: string, more: Partial<KinshipCoupleView> = {}): KinshipCoupleView => ({
  side,
  partnerPersonId,
  relation: 'spouse',
  ended: false,
  unsourced: false,
  children: [],
  possibleMatchIds: [],
  ...more,
});

/** The view of these ways between `p` and `q`, with everyone they name and the couples they run through. */
function viewOf(...ways: Partial<KinshipConnectionView>[]): KinshipView {
  const connections = ways.map((way) => ({ kin: 'kin', ancestorIds: [], toPerson: [], toOther: [], couple: null, kinOf: {}, shared: null, possibleMatchIds: [], alternativeMatchIds: [], ...way }));
  const ids = new Set(['p', 'q']);
  for (const { ancestorIds, toPerson, toOther, couple } of connections) {
    [...ancestorIds, ...(couple ? [couple.partnerPersonId] : [])].forEach((id) => ids.add(id));
    [...toPerson, ...toOther, ...(couple?.children ?? [])].forEach((s) => [s.personId, ...s.links.map((l) => l.parentPersonId)].forEach((id) => ids.add(id)));
  }
  const person = (personId: string): TreePersonView => ({ personId, sex: 'female', untrusted: { nameAsWritten: personId }, life: null });
  const couples = connections.flatMap(({ couple }) =>
    couple && couple.relation !== 'co_parent'
      ? [{ personId: couple.side === 'person' ? 'p' : 'q', partnerPersonId: couple.partnerPersonId, relation: couple.relation, ended: couple.ended, unsourced: couple.unsourced }]
      : [],
  );
  return { personId: 'p', otherPersonId: 'q', people: [...ids].map(person), connections, couples, possibleMatches: [], more: 0 };
}

/** The rows of a chart from top to bottom, each with its people from left to right. */
function rows({ boxes }: KinshipChart): string[][] {
  const tops = [...new Set(boxes.map((b) => b.y))].sort((a, b) => a - b);
  return tops.map((top) => boxes.filter((b) => b.y === top).sort((a, b) => a.x - b.x).map((b) => b.person.personId));
}

const box = (chart: KinshipChart, id: string) => chart.boxes.find((b) => b.person.personId === id)!;
const middle = (chart: KinshipChart, id: string) => box(chart, id).x + chart.boxWidth / 2;
const line = (chart: KinshipChart, key: string) => chart.lines.find((l) => l.key === key)!;

const stretches = (chart: KinshipChart) => chart.lines.flatMap((l) => walk(l.path).stretches);

/** The people whose box a line runs through. */
function runOver(chart: KinshipChart): string[] {
  const within = (at: number, from: number, size: number) => at > from && at < from + size;
  const overlaps = (from: number, to: number, start: number, size: number) => from < start + size && to > start;
  return chart.boxes
    .filter(({ x, y }) =>
      stretches(chart).some(({ upright, at, from, to }) =>
        upright
          ? within(at, x, chart.boxWidth) && overlaps(from, to, y, chart.boxHeight)
          : within(at, y, chart.boxHeight) && overlaps(from, to, x, chart.boxWidth),
      ),
    )
    .map((b) => b.person.personId);
}

/** How many times an upright stretch of one line crosses a level stretch of another, not where they meet. */
function crossed(chart: KinshipChart): number {
  const upright = stretches(chart).filter((s) => s.upright);
  const level = stretches(chart).filter((s) => !s.upright);
  return upright.flatMap((u) => level.filter((l) => l.from < u.at && u.at < l.to && u.from < l.at && l.at < u.to)).length;
}

/** Pairs of uprights of different lines that run side by side closer than one can tell them apart. */
function tooClose(chart: KinshipChart): string[] {
  const upright = chart.lines.flatMap((l) => walk(l.path).stretches.filter((s) => s.upright).map((s) => ({ ...s, key: l.key })));
  const familyOf = (key: string) => key.replace(/^(up|bar|spine):/, '').split(':')[0];
  return upright.flatMap((a, i) =>
    upright
      .slice(i + 1)
      .filter((b) => familyOf(a.key) !== familyOf(b.key) && Math.abs(a.at - b.at) < 10 && Math.min(a.to, b.to) - Math.max(a.from, b.from) > 0)
      .map((b) => `${a.key} ${b.key}`),
  );
}

/** Two cousins who married: p and q are the children of a and b, whose parents are f and m. */
const marriedCousins = viewOf(
  { ancestorIds: ['q'], couple: spouse('person', 'q') },
  { ancestorIds: ['f', 'm'], toPerson: [step('a', 'f', 'm'), step('p', 'a')], toOther: [step('b', 'f', 'm'), step('q', 'b')] },
);

/** p's great-uncle u married q, who is also p's second cousin: one long loop with two ends. */
const longLoop = viewOf(
  { ancestorIds: ['e', 'c'], toPerson: [step('r', 'e', 'c'), step('n', 'r'), step('p', 'n')], toOther: [step('u', 'e', 'c')], couple: spouse('other', 'u') },
  { ancestorIds: ['j', 'm'], toPerson: [step('h', 'j', 'm'), step('t', 'h'), step('p', 't')], toOther: [step('d', 'j', 'm'), step('g', 'd'), step('q', 'g')] },
);

describe('layChart', () => {
  it('puts each generation in a row, and everyone on the chart once', () => {
    const chart = layChart(marriedCousins, Infinity);

    expect(rows(chart)).toEqual([['f', 'm'], ['a', 'b'], ['p', 'q']]);
    expect(box(chart, 'p').ways).toEqual([0, 1]);
    expect(box(chart, 'a').ways).toEqual([1]);
  });

  it('runs straight lines down two lines side by side, and puts a band behind the couple alone', () => {
    const chart = layChart(marriedCousins, Infinity);

    expect(middle(chart, 'a')).toBe(middle(chart, 'p'));
    expect(middle(chart, 'b')).toBe(middle(chart, 'q'));
    expect(chart.bands.map((b) => b.key)).toEqual(['band:p+q']);
    expect(chart.lines.map((l) => l.key).filter((key) => key.includes('p') && key.includes('q'))).toEqual([]);
  });

  it('joins two lines to one ancestor above and one descendant below', () => {
    const chart = layChart(
      viewOf(
        { ancestorIds: ['q'], toPerson: [step('a', 'q'), step('c', 'a'), step('p', 'c', 'd')] },
        { ancestorIds: ['q'], toPerson: [step('b', 'q'), step('d', 'b'), step('p', 'c', 'd')] },
      ),
      Infinity,
    );

    expect(rows(chart)).toEqual([['q'], ['a', 'b'], ['c', 'd'], ['p']]);
    expect(middle(chart, 'q')).toBe(middle(chart, 'p'));
    expect(middle(chart, 'q')).toBe((middle(chart, 'a') + middle(chart, 'b')) / 2);
  });

  it('keeps a generation in its row even when lines must cross for it', () => {
    const chart = layChart(longLoop, Infinity);

    expect(new Set(rows(chart).at(-1))).toEqual(new Set(['p', 'u', 'q']));
    expect(crossed(chart)).toBeLessThanOrEqual(2);
    expect(tooClose(chart)).toEqual([]);
    // Narrow boxes line up differently, so the lines are told apart there too.
    expect(tooClose(layChart(longLoop, 800))).toEqual([]);
    expect(runOver(chart)).toEqual([]);

    // Double first cousins: the parents are two brothers who married two sisters.
    const cousins = layChart(
      viewOf(
        { ancestorIds: ['f', 'm'], toPerson: [step('a', 'f', 'm'), step('p', 'a', 'b')], toOther: [step('c', 'f', 'm'), step('q', 'c', 'd')] },
        { ancestorIds: ['g', 'h'], toPerson: [step('b', 'g', 'h'), step('p', 'a', 'b')], toOther: [step('d', 'g', 'h'), step('q', 'c', 'd')] },
      ),
      Infinity,
    );
    expect(rows(cousins).at(-1)).toEqual(['p', 'q']);
  });

  it('keeps a shorter line in step with a longer one beside it', () => {
    // Second cousins by one parent each, and fourth cousins by the other.
    const cousins = layChart(
      viewOf(
        { ancestorIds: ['e'], toPerson: [step('c', 'e'), step('c2', 'c'), step('p', 'c2', 'a4')], toOther: [step('d', 'e'), step('d2', 'd'), step('q', 'd2', 'b4')] },
        {
          ancestorIds: ['x'],
          toPerson: [step('a1', 'x'), step('a2', 'a1'), step('a3', 'a2'), step('a4', 'a3'), step('p', 'c2', 'a4')],
          toOther: [step('b1', 'x'), step('b2', 'b1'), step('b3', 'b2'), step('b4', 'b3'), step('q', 'd2', 'b4')],
        },
      ),
      Infinity,
    );
    expect(rows(cousins).map((row) => [...row].sort())).toEqual([['x'], ['a1', 'b1'], ['a2', 'b2', 'e'], ['a3', 'b3', 'c', 'd'], ['a4', 'b4', 'c2', 'd2'], ['p', 'q']]);

    // q is the first cousin of p's spouse s, and p's third cousin.
    const inLaws = layChart(
      viewOf(
        { ancestorIds: ['e'], toPerson: [step('c', 'e'), step('s', 'c')], toOther: [step('d', 'e'), step('q', 'd', 'b3')], couple: spouse('person', 's') },
        {
          ancestorIds: ['x'],
          toPerson: [step('a1', 'x'), step('a2', 'a1'), step('a3', 'a2'), step('p', 'a3')],
          toOther: [step('b1', 'x'), step('b2', 'b1'), step('b3', 'b2'), step('q', 'd', 'b3')],
        },
      ),
      Infinity,
    );
    expect(rows(inLaws).map((row) => [...row].sort())).toEqual([['x'], ['a1', 'b1'], ['a2', 'b2', 'e'], ['a3', 'b3', 'c', 'd'], ['p', 'q', 's']]);
  });

  it('finds an arrangement where no lines cross when there is one', () => {
    // p married their cousin i, and q is the child of i's sibling g.
    const chart = layChart(
      viewOf(
        { ancestorIds: ['b', 'v'], toPerson: [step('i', 'b', 'v')], toOther: [step('g', 'b', 'v'), step('q', 'g')], couple: spouse('person', 'i') },
        { ancestorIds: ['f', 'm'], toPerson: [step('a', 'f', 'm'), step('p', 'a')], toOther: [step('b', 'f', 'm'), step('g', 'b', 'v'), step('q', 'g')] },
      ),
      Infinity,
    );

    expect(crossed(chart)).toBe(0);
    expect(runOver(chart)).toEqual([]);
  });

  it('narrows the boxes to fit, down to the narrowest', () => {
    const wide = layChart(longLoop, Infinity);
    const fitted = layChart(longLoop, 800);

    expect(fitted.width).toBeLessThanOrEqual(800);
    expect(fitted.boxWidth).toBeLessThan(wide.boxWidth);
    expect(rows(fitted)).toEqual(rows(wide));
    expect(layChart(longLoop, 100).boxWidth).toBe(152);
  });

  it('settles three ways through married cousins without spreading them out', () => {
    // r and s are first cousins who married, both grandchildren of j and m, and t is a cousin of s by c and d too.
    const chart = layChart(
      viewOf(
        { ancestorIds: ['j', 'm'], toPerson: [step('a', 'j', 'm'), step('p', 'a')], toOther: [step('b', 'j', 'm'), step('q', 'b', 'e')] },
        { ancestorIds: ['j', 'm'], couple: spouse('person', 's'), toPerson: [step('k', 'j', 'm'), step('s', 'k', 'l')], toOther: [step('b', 'j', 'm'), step('q', 'b', 'e')] },
        { ancestorIds: ['c', 'd'], couple: spouse('person', 's'), toPerson: [step('l', 'c', 'd'), step('s', 'k', 'l')], toOther: [step('e', 'c', 'd'), step('q', 'b', 'e')] },
      ),
      Infinity,
    );

    const widest = Math.max(...rows(chart).map((row) => row.length));
    expect(chart.width).toBeLessThan((widest + 1) * (chart.boxWidth + 28));
    expect(runOver(chart)).toEqual([]);
  });

  it('keeps the line of a parent clear of the other parent, who descends from them', () => {
    const chart = layChart(
      viewOf({ ancestorIds: ['n'], toPerson: [step('n', 'f'), step('p', 'f', 'n')], toOther: [step('q', 'n')] }),
      Infinity,
    );

    expect(rows(chart).slice(0, 2)).toEqual([['f'], ['n']]);
    expect(runOver(chart)).toEqual([]);
  });

  it('keeps clear of the boxes between when a line skips a row', () => {
    // q is p's great-uncle's child, and p a great-grandchild: q is level with nobody in between.
    const chart = layChart(
      viewOf(
        { ancestorIds: ['f', 'm'], toPerson: [step('a', 'f', 'm'), step('b', 'a'), step('p', 'b')], toOther: [step('q', 'f', 'm')] },
        { ancestorIds: ['x'], toPerson: [step('b', 'x', 'a'), step('p', 'b')], toOther: [step('q', 'x')] },
      ),
      Infinity,
    );

    expect(runOver(chart)).toEqual([]);
  });

  it('branches three or more children off one line, and stands two side by side', () => {
    const children = (...ids: string[]) =>
      layChart(viewOf({ ancestorIds: ['q'], couple: spouse('person', 'q', { relation: 'co_parent', children: ids.map((id) => step(id, 'p', 'q')) }) }), Infinity);

    expect(rows(children('a', 'b'))).toEqual([['p', 'q'], ['a', 'b']]);
    const chart = children('a', 'b', 'c', 'd', 'e');
    expect(rows(chart)).toEqual([['p', 'q'], ['a', 'b'], ['c', 'd'], ['e']]);
    expect(chart.lines.filter((l) => l.key.startsWith('spine:'))).toHaveLength(1);
    expect(chart.bands).toEqual([]);
    expect(runOver(chart)).toEqual([]);
  });

  it('stands two shared children the eldest first, whichever way round the chart falls', () => {
    const children = [step('elder', 'p', 'd'), step('younger', 'p', 'd')];
    const coParent = { relation: 'co_parent' as const, children };
    // q is the father of p's co-parent d, and then the co-parent of p's own child d.
    const father = layChart(viewOf({ ancestorIds: ['q'], toOther: [], toPerson: [step('d', 'q')], couple: spouse('person', 'd', coParent) }), Infinity);
    const inLaw = layChart(
      viewOf({
        ancestorIds: ['p'],
        toOther: [step('d', 'p')],
        couple: spouse('other', 'd', { relation: 'co_parent', children: [step('elder', 'q', 'd'), step('younger', 'q', 'd')] }),
      }),
      Infinity,
    );

    for (const chart of [father, inLaw]) {
      expect(rows(chart).at(-1)).toEqual(['elder', 'younger']);
    }
  });

  it('writes a couple on two rows over one of them, and not on the band of another', () => {
    // p was married to f, and then parted from f's child q.
    const view = viewOf(
      { ancestorIds: ['q'], couple: spouse('person', 'q', { ended: true }) },
      { ancestorIds: ['f'], toOther: [step('q', 'f')], couple: spouse('person', 'f') },
    );
    const chart = layChart(view, Infinity);

    // The two compared are the ones who stand together.
    expect(rows(chart).map((row) => row.length)).toEqual([1, 2]);
    expect(chart.bands.map((b) => b.key.slice('band:'.length).split('+').sort())).toEqual([['p', 'q']]);
    const texts = chart.notes.map((n) => n.marks.map((m) => m.text));
    expect(texts).toEqual([['Former couple'], ['Wife of f']]);
    const wifeOfF = chart.notes[1];
    expect(wifeOfF.x).toBe(middle(chart, 'p'));
    expect(wifeOfF.y + noteHeight).toBeLessThanOrEqual(box(chart, 'p').y);
  });

  it('keeps other couples level beside one that cannot be', () => {
    // f and m are the parents of r and u, and q is u's wife. f is also recorded as married to his grandchild n.
    const view = viewOf({
      ancestorIds: ['f', 'm'],
      toPerson: [step('r', 'f', 'm'), step('n', 'r'), step('p', 'n')],
      toOther: [step('u', 'f', 'm')],
      couple: spouse('other', 'u'),
    });
    const more = (personId: string, partnerPersonId: string) => ({ personId, partnerPersonId, relation: 'spouse' as const, ended: false, unsourced: false });
    const chart = layChart({ ...view, couples: [more('f', 'n'), more('f', 'm'), ...view.couples] }, Infinity);

    expect(rows(chart).map((row) => [...row].sort())).toEqual([['f', 'm'], ['q', 'r', 'u'], ['n'], ['p']]);
    expect(chart.bands.map((b) => b.key.slice('band:'.length).split('+').sort())).toEqual([
      ['f', 'm'],
      ['q', 'u'],
    ]);
  });

  it('stands someone between two people they had children with', () => {
    const chart = layChart(
      viewOf({ ancestorIds: ['h'], toPerson: [step('p', 'h', 'e')], toOther: [step('q', 'h', 's')] }),
      Infinity,
    );

    expect(rows(chart)).toEqual([['e', 'h', 's'], ['p', 'q']]);
    expect(crossed(chart)).toBe(0);
  });

  it('dashes non-birth ties and marks challenged links, a parent at a time, naming the parent when it holds for one alone', () => {
    const chart = layChart(viewOf({ ancestorIds: ['f', 'm'], toPerson: [step('p', 'f~', 'm')], toOther: [step('q', 'f~', 'm')] }), Infinity);

    expect(line(chart, 'up:f+m:f').dashed).toBe(true);
    expect(line(chart, 'up:f+m:m').dashed).toBe(false);
    expect(line(chart, 'down:p').dashed).toBe(true);
    expect(chart.lines.every((l) => !l.challenged)).toBe(true);
    expect(chart.notes.map((n) => n.marks.map((m) => m.text))).toEqual([['Adopted (f)'], ['Adopted (f)']]);

    const challenged = layChart(viewOf({ ancestorIds: ['p'], toOther: [step('q', 'p!')] }), Infinity);
    expect(challenged.lines.every((l) => l.challenged && l.dashed)).toBe(true);
    expect(challenged.notes.map((n) => n.marks.map((m) => m.text))).toEqual([['Challenged']]);
  });

  it('keeps a shared bar dashed when every underlying link is dashed by a mix of adopted and challenged ties', () => {
    const chart = layChart(viewOf({ ancestorIds: ['f', 'm'], toPerson: [step('p', 'f~', 'm!')], toOther: [step('q', 'f~', 'm!')] }), Infinity);

    expect(line(chart, 'bar:f+m')).toMatchObject({ dashed: true, challenged: false });
    expect(chart.routes[0].find((l) => l.key === '0:p:bar')).toMatchObject({ dashed: true, challenged: false });
  });

  it('marks a challenged link when the parent has an unchallenged one to another child', () => {
    const chart = layChart(viewOf({ ancestorIds: ['f', 'm'], toPerson: [step('p', 'f!', 'm')], toOther: [step('q', 'f', 'm')] }), Infinity);

    expect(chart.lines.filter((l) => l.challenged).map((l) => l.key)).toEqual(['down:p']);
    expect(chart.routes[0].filter((l) => l.challenged).map((l) => l.key)).toEqual(['0:p:f!-p', '0:p']);
  });

  it('dashes a link that rests on a match, and draws the couple of a way through one', () => {
    // By the match f is p's father and m is married to q.
    const chart = layChart(
      viewOf({ ancestorIds: ['f'], toPerson: [step('p', 'f?')], toOther: [step('m', 'f')], couple: spouse('other', 'm'), possibleMatchIds: ['m1'] }),
      Infinity,
    );

    expect(line(chart, 'down:p')).toMatchObject({ dashed: true, challenged: false });
    expect(line(chart, 'down:m').dashed).toBe(false);
    expect(chart.routes[0].find((l) => l.key === '0:p')!.dashed).toBe(true);
    expect(chart.notes.map((n) => n.marks)).toEqual([[{ kind: 'possible', text: 'Possible match' }]]);
    expect(chart.bands.map((b) => b.key.slice('band:'.length).split('+').sort())).toEqual([['m', 'q']]);
    expect(box(chart, 'p').tie).toBe('Daughter of f, possible match');
  });

  it('draws one relationship to either person of a pair on different ways', () => {
    const [own, others] = [step('p', 'a'), step('p', 'b?')];
    others.links[0].relationshipId = own.links[0].relationshipId;
    const chart = layChart(
      viewOf(
        { ancestorIds: ['a'], toPerson: [own], toOther: [step('q', 'a')] },
        { ancestorIds: ['g'], toPerson: [step('b', 'g'), others], toOther: [step('c', 'g'), step('q', 'c')], possibleMatchIds: ['m1'] },
      ),
      Infinity,
    );

    expect(line(chart, 'up:a+b:a')).toMatchObject({ dashed: false });
    expect(line(chart, 'up:a+b:b')).toMatchObject({ dashed: true });
    expect(chart.routes.map((route) => route.length > 0)).toEqual([true, true]);
  });

  it('leaves a couple out of the ways that do not run through them', () => {
    const { bands, notes } = layChart(
      viewOf(
        { ancestorIds: ['q'], couple: spouse('person', 'q', { ended: true }) },
        { ancestorIds: ['f'], toPerson: [step('p', 'f')], toOther: [step('q', 'f')] },
      ),
      Infinity,
    );

    expect(bands[0].ways).toEqual([0]);
    expect(notes[0].ways).toEqual([0]);
  });

  it('puts a band behind a couple no way runs through, on the ways that both are on', () => {
    const grandparents = { personId: 'f', partnerPersonId: 'm', relation: 'spouse' as const, ended: true, unsourced: false };
    const chart = layChart({ ...marriedCousins, couples: [...marriedCousins.couples, grandparents] }, Infinity);

    expect(rows(chart)[0]).toEqual(['f', 'm']);
    expect(chart.bands.map((b) => [b.key, b.ways])).toEqual([
      ['band:f+m', [1]],
      ['band:p+q', [0]],
    ]);
    expect(chart.notes.map((n) => n.marks.map((m) => m.text))).toEqual([['Former couple']]);
    expect(box(chart, 'm').tie).toBe('Former wife of f');
  });

  it('gives each couple a band of their own when a child of one from each brings them side by side', () => {
    // The brothers p and d married a and q, and p and q have the child k.
    const chart = layChart(
      viewOf(
        { ancestorIds: ['q'], couple: spouse('person', 'q', { relation: 'co_parent', children: [step('k', 'p', 'q')] }) },
        { ancestorIds: ['f'], toPerson: [step('p', 'f')], toOther: [step('d', 'f')], couple: spouse('other', 'd') },
        { ancestorIds: ['g'], toPerson: [step('a', 'g')], toOther: [step('q', 'g')], couple: spouse('person', 'a') },
      ),
      Infinity,
    );

    const [first, second] = [...chart.bands].sort((a, b) => a.x - b.x);
    expect([first, second].map((b) => [b.key, b.ways])).toEqual([
      ['band:a+p', [2]],
      ['band:q+d', [1]],
    ]);
    expect(first.x + first.width).toBeLessThanOrEqual(second.x);
  });

  it('tells the notes of two couples apart', () => {
    const { notes } = layChart(
      viewOf(
        { ancestorIds: ['q'], couple: spouse('person', 's', { ended: true }), toPerson: [step('s', 'q')] },
        { ancestorIds: ['q'], couple: spouse('person', 't', { ended: true }), toPerson: [step('t', 'q')] },
      ),
      Infinity,
    );

    expect(new Set(notes.map((n) => n.key)).size).toBe(2);
  });

  it('writes on a couple that they have parted', () => {
    const chart = layChart(viewOf({ ancestorIds: ['q'], couple: spouse('person', 'q', { ended: true, unsourced: true }) }), Infinity);

    expect(chart.notes.map((n) => n.marks.map((m) => m.text))).toEqual([['Former couple']]);
    expect(box(chart, 'p').tie).toBe('Former wife of q');
    // The note stands on the edge of the band, clear of the box.
    expect(chart.notes[0].y + noteHeight).toBeLessThanOrEqual(box(chart, 'p').y + noteHeight / 2);
  });

  it('says whose child each is, for a screen reader', () => {
    const chart = layChart(marriedCousins, Infinity);

    expect(box(chart, 'a').tie).toBe('Daughter of f and m');
    expect(box(chart, 'q').tie).toBe('Daughter of b, wife of p');
    expect(box(chart, 'f').tie).toBeNull();
  });

  it('gives the lines of each way alone', () => {
    const { routes } = layChart(marriedCousins, Infinity);

    expect(routes.map((lines) => lines.map((l) => l.key))).toEqual([[], ['1:a:f-a', '1:a:m-a', '1:a:bar', '1:a', '1:p:a-p', '1:p', '1:b:f-b', '1:b:m-b', '1:b:bar', '1:b', '1:q:b-q', '1:q']]);
  });

  it('draws people related in a loop, as bad data may have them', () => {
    const chart = layChart(
      viewOf({ ancestorIds: ['a'], toPerson: [step('b', 'a'), step('p', 'b')], toOther: [step('q', 'a')] }, { ancestorIds: ['b'], toPerson: [step('p', 'b')], toOther: [step('a', 'b'), step('q', 'a')] }),
      Infinity,
    );

    expect(chart.boxes.map((b) => b.person.personId).sort()).toEqual(['a', 'b', 'p', 'q']);
  });

  it('draws three children two share even when their ancestors go round in a loop', () => {
    const children = ['k', 'l', 'm'].map((id) => step(id, 'p', 'q'));
    const chart = layChart(
      viewOf(
        { ancestorIds: ['q'], couple: spouse('person', 'q', { relation: 'co_parent', children }) },
        { ancestorIds: ['a'], toPerson: [step('p', 'a')], toOther: [step('b', 'a'), step('q', 'b')] },
        { ancestorIds: ['b'], toPerson: [step('a', 'b'), step('p', 'a')], toOther: [step('q', 'b')] },
      ),
      Infinity,
    );

    expect(chart.boxes.map((b) => b.person.personId).sort()).toEqual(['a', 'b', 'k', 'l', 'm', 'p', 'q']);
  });

  it('leaves room at its edges for a note wider than the box under it, and for every line', () => {
    const long = 'Maria Concepcion Alagon';
    const view = viewOf({ ancestorIds: [long, 'n'], toPerson: [step('p', `${long}!`, 'n')], toOther: [step('q', `${long}!`, 'n')] });
    const chart = layChart(view, 300);

    expect(chart.notes).toHaveLength(2);
    // These are as wide as a note can be.
    const reach = widestNote(chart.boxWidth) / 2;
    expect(Math.min(...chart.notes.map((n) => n.x))).toBeGreaterThanOrEqual(reach);
    expect(Math.max(...chart.notes.map((n) => n.x))).toBeLessThanOrEqual(chart.width - reach);
    const xs = chart.lines.flatMap((l) => walk(l.path).points.map((point) => point.x));
    expect(Math.min(...xs)).toBeGreaterThanOrEqual(0);
    expect(Math.max(...xs)).toBeLessThanOrEqual(chart.width);
  });

  it('draws a couple of whom one descends from the other', () => {
    const chart = layChart(
      viewOf({ ancestorIds: ['q'], couple: spouse('person', 'q') }, { ancestorIds: ['q'], toPerson: [step('a', 'q'), step('p', 'a')] }),
      Infinity,
    );

    expect(rows(chart)).toEqual([['q'], ['a'], ['p']]);
  });
});
