import { kinWord, label, lifeStatusLabel, relationshipTypeLabel, sexLabel, valueText } from './labels';
import type { LifeStatusView } from './models';
import { citationNameRoles } from './vocabulary';

describe('labels', () => {
  it('words the couple types and the marriage kinds, and a value only when its type lists terms', () => {
    expect(['engagement', 'marriage_intention', 'separation', 'divorce', 'annulment', 'partnership'].map(label)).toEqual([
      'Engagement',
      'Intention to marry',
      'Separation',
      'Divorce',
      'Annulment',
      'Partnership',
    ]);
    expect(['civil', 'religious', 'customary', 'civil_union'].map(label)).toEqual(['Civil', 'Religious', 'Customary', 'Civil union']);
    expect(valueText('marriage', 'civil_union')).toBe('Civil union');
    expect(valueText('partnership', 'common law')).toBe('common law');
    expect(valueText('occupation', 'civil')).toBe('civil');
    expect(valueText('marriage', null)).toBeNull();
  });

  it('gives every stored term its plain words and never an underscore', () => {
    expect(label('paternal_surname')).toBe('Paternal surname');
    expect(label('familysearch')).toBe('FamilySearch');
    expect(label('relation_to_head')).toBe('Relation to head');
    expect(label('adopted')).toBe('adopted');
    expect(citationNameRoles.map(label)).toEqual(['Godparent', 'Witness', 'Officiant', 'Other']);
    expect(label(null)).toBe('');
    expect(sexLabel('male')).toBe('Male');
    expect(sexLabel(null)).toBe('Sex unknown');
    const life = (status: 'living' | 'deceased' | 'unknown', reason: LifeStatusView['reason'], year: number | null = null) =>
      lifeStatusLabel({ status, reason, year });
    expect(life('living', 'birth', 1952)).toBe('Living · born 1952');
    expect(life('living', 'baptism', 1952)).toBe('Living · baptised 1952');
    expect(life('unknown', 'no_dates')).toBe('Life status unknown · no death or birth recorded');
    expect(life('deceased', 'death')).toBe('Deceased · death recorded');
    expect(life('deceased', 'burial')).toBe('Deceased · burial recorded');
    expect(life('deceased', 'birth', 1880)).toBe('Deceased · born 1880');
    expect(life('deceased', 'baptism', 1880)).toBe('Deceased · baptised 1880');
    expect(life('deceased', 'own_fact', 1890)).toBe('Deceased · recorded in 1890');
    expect(life('deceased', 'child', 1925)).toBe('Deceased · child born by 1925');
    expect(life('deceased', 'parent_death', 1901)).toBe('Deceased · parent died by 1901');
    expect(life('deceased', 'parent', 1838)).toBe('Deceased · parent born by 1838');
    expect(life('unknown', 'conflict')).toBe('Life status unknown · dates too far apart');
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
    expect(kinWord('partner', 'male')).toBe('Partner');
    expect(kinWord('partner', null)).toBe('Partner');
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
