import type { ExpressionSpecification, GeoJSONSourceSpecification } from 'maplibre-gl';
import type { MapPoint } from './map-canvas';

/** The logo's purple. A white ring sets it off from a light and a dark map alike, so pins look the same in both themes. */
export const pinPaint = { 'circle-color': '#6c329f', 'circle-stroke-color': '#ffffff', 'circle-stroke-width': 2 } as const;

const { 'circle-color': purple, 'circle-stroke-color': white } = pinPaint;

/** The same colours for pins of which some are hollow: those whose property `exact` is false have the two the other way round. */
export const exactPinPaint: { fill: ExpressionSpecification; edge: ExpressionSpecification } = {
  fill: ['case', ['get', 'exact'], purple, white],
  edge: ['case', ['get', 'exact'], white, purple],
};

/** The font of what is written on pins, which the OpenFreeMap styles have. For a style without it, MapLibre draws the text in a font of the browser's. */
export const pinFont = ['Noto Sans Regular'];

/** What a click on a pin chooses of the things there: the only one, or of several the one chosen before. Otherwise none, and the popup asks. */
export function chosenAt<T>(here: readonly T[], chosen: T | null): T | null {
  return here.length === 1 ? here[0] : (here.find((one) => one === chosen) ?? null);
}

/** A pin, with what a layer or a popup needs to know of it. */
export interface MapPin {
  point: MapPoint;
  properties?: Readonly<Record<string, string | number | boolean>>;
}

/** The pins as a map's source, a later one drawn over an earlier one. */
export function pinSource(pins: readonly MapPin[]): GeoJSONSourceSpecification {
  return {
    type: 'geojson',
    data: {
      type: 'FeatureCollection',
      features: pins.map(({ point, properties = {} }) => ({
        type: 'Feature',
        properties,
        geometry: { type: 'Point', coordinates: [point.longitude, point.latitude] },
      })),
    },
  };
}

/** How close a map of one place alone looks, by how many places it is in: a country, a province, then a town or smaller. */
export function zoomForDepth(depth: number): number {
  return [5, 8][depth] ?? 12;
}
