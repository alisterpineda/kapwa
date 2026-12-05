import { kinWord, label, livingLabel, relationshipTypeLabel, sexLabel } from './labels';

describe('labels', () => {
  it('gives every stored term its plain words and never an underscore', () => {
    expect(label('marital_status')).toBe('Marital status');
    expect(label('paternal_surname')).toBe('Paternal surname');
    expect(label('familysearch')).toBe('FamilySearch');
    expect(label('relation_to_head')).toBe('Relation to head');
    expect(label('single')).toBe('Single');
    expect(label('adopted')).toBe('adopted');
    expect(label(null)).toBe('');
    expect(sexLabel('male')).toBe('Male');
    expect(sexLabel(null)).toBe('Sex unknown');
    expect(livingLabel('unknown')).toBe('Living status unknown');
    expect(kinWord('parent', 'male')).toBe('Father');
    expect(kinWord('parent', 'other')).toBe('Parent');
    expect(kinWord('child', 'female')).toBe('Daughter');
    expect(kinWord('spouse', null)).toBe('Spouse');
    expect(kinWord('spouse', 'male')).toBe('Husband');
    expect(kinWord('child', 'male')).toBe('Son');
    expect(kinWord('parent', 'female')).toBe('Mother');
    expect(kinWord('spouse', 'female')).toBe('Wife');
    expect(kinWord('sibling', 'male')).toBe('Brother');
    expect(kinWord('sibling', 'female')).toBe('Sister');
    expect(kinWord('sibling', null)).toBe('Sibling');
  });

  it('words each relationship type for the citation screen', () => {
    expect(['birth', 'adopted', 'foster', 'step', 'guardian', 'unknown'].map(relationshipTypeLabel)).toEqual([
      'By birth',
      'Adopted',
      'Foster',
      'Step',
      'Guardian',
      'Unknown',
    ]);
    expect(relationshipTypeLabel('marriage')).toBe('Marriage');
  });
});
