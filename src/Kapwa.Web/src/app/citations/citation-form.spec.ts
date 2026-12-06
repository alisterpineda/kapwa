import { NameRow, emptyName, namesSummary } from './citation-form';

function name(key: number, nameAsWritten: string, link: NameRow['link'], removed = false): NameRow {
  return { ...emptyName(key), nameAsWritten, link, personId: link === 'person' ? `p${key}` : null, removed };
}

describe('citation form', () => {
  it('counts the names a citation writes and those not linked to anyone', () => {
    const rows = [
      name(0, 'Eleuterio', 'person'),
      name(1, 'Vicente', 'none'),
      name(2, 'Pedro', 'none', true),
      name(3, 'Ana', 'new'),
      emptyName(4),
    ];
    expect(namesSummary(rows)).toBe('3 names · 1 not linked');
    expect(namesSummary([name(0, 'Eleuterio', 'person'), name(1, 'Ana', 'new'), emptyName(2)])).toBe('2 names');
    expect(namesSummary([name(0, 'Eleuterio', 'person'), emptyName(1)])).toBe('1 name');
    const describedOnly = { ...emptyName(1), description: 'padrino' };
    const clearedStored = { ...name(2, '  ', 'none'), id: 'n2' };
    expect(namesSummary([name(0, 'Antonio', 'none'), describedOnly, clearedStored, emptyName(3)])).toBe('1 name · 1 not linked');
  });
});
