import { afterEach, describe, expect, it, vi } from 'vitest';
import { suggestPassword, suggestedWords } from './suggested-password';

describe('suggestPassword', () => {
  afterEach(() => vi.restoreAllMocks());

  it('suggests five words from a list that every byte picks from evenly', () => {
    expect(suggestedWords).toHaveLength(256);
    expect(new Set(suggestedWords).size).toBe(256);
    expect(suggestedWords.filter((word) => !/^[a-z]{4,6}$/.test(word))).toEqual([]);

    vi.spyOn(crypto, 'getRandomValues').mockImplementation((array) => {
      (array as Uint8Array).set([0, 255, 1, 254, 2]);
      return array;
    });
    expect(suggestPassword()).toBe([0, 255, 1, 254, 2].map((byte) => suggestedWords[byte]).join(' '));
  });
});
