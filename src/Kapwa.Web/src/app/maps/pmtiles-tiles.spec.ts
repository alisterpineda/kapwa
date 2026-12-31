import { Protocol } from 'pmtiles';
import { expect, vi } from 'vitest';
import { pmtilesTiles } from './pmtiles-tiles';

describe('pmtilesTiles', () => {
  afterEach(() => vi.unstubAllGlobals());

  it('asks for an archive again after a request of it failed', async () => {
    const fetched = vi.fn().mockRejectedValue(new TypeError('Failed to fetch'));
    vi.stubGlobal('fetch', fetched);
    const tiles = pmtilesTiles(new Protocol());
    const ask = (url: string) => tiles({ url, type: 'json' }, new AbortController());

    await expect(ask('pmtiles://https://maps.example/a.pmtiles')).rejects.toThrow('Failed to fetch');
    await expect(ask('pmtiles://https://maps.example/a.pmtiles')).rejects.toThrow('Failed to fetch');
    expect(fetched).toHaveBeenCalledTimes(2);
  });
});
