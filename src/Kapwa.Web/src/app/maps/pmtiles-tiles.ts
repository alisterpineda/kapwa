import type { AddProtocolAction } from 'maplibre-gl';
import type { Protocol } from 'pmtiles';

const scheme = 'pmtiles://';

/**
 * What answers MapLibre's requests for `pmtiles://` addresses. PMTiles keeps the answer to its first request of an archive
 * for as long as the page is open, also when that request failed, so an archive is forgotten when one of its requests
 * fails, and the next one asks for it anew.
 */
export function pmtilesTiles(protocol: Protocol): AddProtocolAction {
  return async (request, abortController) => {
    try {
      return await protocol.tile(request, abortController);
    } catch (error) {
      if (!abortController.signal.aborted) {
        // A tile's address goes on after its archive's.
        const address = request.url.slice(scheme.length);
        for (const archive of [...protocol.tiles.keys()]) {
          if (address === archive || address.startsWith(`${archive}/`)) {
            protocol.tiles.delete(archive);
          }
        }
      }
      throw error;
    }
  };
}
