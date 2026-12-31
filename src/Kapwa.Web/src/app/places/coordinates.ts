import { Coordinates } from '../core/models';
import { textOrNull } from '../edit/save-state';
import type { MapPoint } from '../maps/map-canvas';

/** Where the coordinates are on a map, or null when there are none. */
export function pointOf({ latitude, longitude }: Coordinates): MapPoint | null {
  return latitude === null || longitude === null ? null : { latitude, longitude };
}

/** The coordinates as shown: "9.744167° N, 123.84° E", or null when there are none. */
export function coordinatesText({ latitude, longitude }: Coordinates): string | null {
  if (latitude === null || longitude === null) {
    return null;
  }
  return `${degreesText(latitude, 'N', 'S')}, ${degreesText(longitude, 'E', 'W')}`;
}

function degreesText(degrees: number, positive: string, negative: string): string {
  return `${Math.abs(degrees)}° ${degrees < 0 ? negative : positive}`;
}

/** The degrees a text box holds, null when it is blank, or undefined when it is not a decimal number from -limit to limit. */
export function readDegrees(text: string, limit: number): number | null | undefined {
  const typed = textOrNull(text);
  if (typed === null) {
    return null;
  }
  const degrees = /^[+-]?(\d+\.?\d*|\.\d+)$/.test(typed) ? Number(typed) : NaN;
  return Math.abs(degrees) <= limit ? degrees : undefined;
}
