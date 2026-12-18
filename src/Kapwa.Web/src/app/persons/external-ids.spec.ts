import { externalIdProblem, externalIdUrl, suggestedExternalId } from './external-ids';

describe('suggestedExternalId', () => {
  it('finds the ID in a pasted FamilySearch link', () => {
    expect(suggestedExternalId('familysearch', 'https://www.familysearch.org/tree/person/details/LZ6M-QX4')).toBe('LZ6M-QX4');
    expect(suggestedExternalId('familysearch', 'https://www.familysearch.org/ark:/61903/4:1:LZ6M-QX4')).toBe('LZ6M-QX4');
    expect(suggestedExternalId('familysearch', 'https://ancestors.familysearch.org/en/LZ6M-QX4/maria-santos-1900-1980')).toBe('LZ6M-QX4');
  });

  it('suggests the upper-case ID for one typed in lower case', () => {
    expect(suggestedExternalId('familysearch', 'lz6m-qx4')).toBe('LZ6M-QX4');
  });

  it('suggests nothing for an ID as typed, text with no ID or a record ID', () => {
    expect(suggestedExternalId('familysearch', 'LZ6M-QX4')).toBeNull();
    expect(suggestedExternalId('familysearch', ' LZ6M-QX4 ')).toBeNull();
    expect(suggestedExternalId('familysearch', 'Maria Santos')).toBeNull();
    expect(suggestedExternalId('familysearch', 'https://www.familysearch.org/ark:/61903/1:1:QV9X-TGHN')).toBeNull();
    expect(suggestedExternalId('other', 'https://example.org/LZ6M-QX4')).toBeNull();
  });
});

describe('externalIdUrl', () => {
  it('links a FamilySearch ID to its person page and other systems nowhere', () => {
    expect(externalIdUrl('familysearch', 'LZ6M-QX4')).toBe('https://www.familysearch.org/ark:/61903/4:1:LZ6M-QX4');
    expect(externalIdUrl('other', 'LZ6M-QX4')).toBeNull();
  });
});

describe('externalIdProblem', () => {
  it('takes a FamilySearch ID as FamilySearch writes it and nothing else', () => {
    expect(externalIdProblem('familysearch', 'LZ6M-QX4')).toBeNull();
    for (const value of ['gffg', 'lz6m-qx4', 'LZ6MQX4', 'https://www.familysearch.org/tree/person/details/LZ6M-QX4', 'QV9X-TGHN']) {
      expect(externalIdProblem('familysearch', value), value).toBe(
        'A FamilySearch ID looks like LZ6M-QX4: four capital letters or digits, a hyphen and three more.',
      );
    }
  });
});
