import { countText } from './counts';

describe('countText', () => {
  it('uses singular for 1 and plural otherwise', () => {
    expect(countText(0, 'citation')).toBe('0 citations');
    expect(countText(1, 'citation')).toBe('1 citation');
    expect(countText(3, 'citation')).toBe('3 citations');
    expect(countText(1, 'repository', 'repositories')).toBe('1 repository');
    expect(countText(2, 'repository', 'repositories')).toBe('2 repositories');
  });
});
