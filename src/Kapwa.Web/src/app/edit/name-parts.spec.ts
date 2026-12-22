import { inWrittenOrder, suggestedSplit } from './name-parts';

describe('suggestedSplit', () => {
  it.each([
    ['Ana Reyes', 'Ana', 'Reyes'],
    ['Juan dela Cruz', 'Juan', 'dela Cruz'],
    ['Juan Dela Cruz', 'Juan', 'Dela Cruz'],
    ['Maria de los Santos', 'Maria', 'de los Santos'],
    ['Johann Sebastian Bach', 'Johann Sebastian', 'Bach'],
    ['Ludwig van Beethoven', 'Ludwig', 'van Beethoven'],
    ['Jose Cruz y Santos', 'Jose', 'Cruz y Santos'],
    ['Juan Cruz Jr.', 'Juan', 'Cruz'],
  ])('splits %s', (name, given, surname) => {
    expect(suggestedSplit(name)).toEqual({ given, surname });
  });

  it.each(['', '  ', 'Sukarno', 'Cruz, Juan', 'Juan "Jun" Cruz', '李白', 'Juan Jr.'])('suggests nothing for "%s"', (name) => {
    expect(suggestedSplit(name)).toBeNull();
  });
});

describe('inWrittenOrder', () => {
  const given = { type: 'given', value: 'Văn An' };
  const surname = { type: 'surname', value: 'Nguyễn' };

  it('puts the parts in the order the name writes them', () => {
    expect(inWrittenOrder('Nguyễn Văn An', [given, surname])).toEqual([surname, given]);
  });

  it('finds a word the name writes twice once for each part', () => {
    const cruz = [
      { type: 'paternal_surname', value: 'Cruz' },
      { type: 'maternal_surname', value: 'Cruz' },
    ];
    expect(inWrittenOrder('Ana Cruz Cruz', cruz)).toEqual(cruz);
  });

  it('keeps a part the name leaves out in its place, and orders the others', () => {
    const nickname = { type: 'nickname', value: 'Andy' };
    expect(inWrittenOrder('Nguyễn Văn An', [given, surname, nickname])).toEqual([surname, given, nickname]);
    expect(inWrittenOrder('Nguyễn Văn An', [{ type: 'suffix', value: '-' }, surname, given]).map((p) => p.type)).toEqual(['suffix', 'surname', 'given']);
  });

  it.each(['Juan de la Cruz, Jr.', 'Juan "Jun" de la Cruz', 'Juan de la Cruz (Jun)'])('finds the words of %s through their punctuation', (name) => {
    const parts = [
      { type: 'given', value: 'Juan' },
      { type: 'surname', value: 'Cruz' },
      { type: 'surname_prefix', value: 'de la' },
    ];
    expect(inWrittenOrder(name, parts).map((p) => p.type)).toEqual(['given', 'surname_prefix', 'surname']);
  });
});
