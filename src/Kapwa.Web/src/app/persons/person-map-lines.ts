import { countText } from '../core/counts';
import { formatDate } from '../core/dates';
import { PersonMapStop } from '../core/models';
import { factKind } from '../core/vocabulary';
import { MapPoint } from '../maps/map-canvas';
import { compareInLife, joinKnown, ownedFactTitle } from './person-lines';

/** A stop of a person's map, with the later accounts of the same thing. */
export interface StopRow {
  stop: PersonMapStop;
  /** Its place in the order of the dated stops, from 1. Null for an undated one. */
  number: number | null;
  alternatives: PersonMapStop[];
}

/** The stops drawn at one point, in the order of their rows. */
export interface StopPin {
  key: string;
  point: MapPoint;
  rows: StopRow[];
}

/**
 * The stops as rows: the dated in the order of Life and numbered, then the undated. An alternative is under the first
 * account of its type, as in Life, or a row of its own when that one has no stop. `stops` come in the server's order.
 */
export function stopRows(stops: readonly PersonMapStop[]): StopRow[] {
  const isPreferred = (stop: PersonMapStop) => stop.isOwnFact && !stop.isAlternative;
  const preferredOf = (stop: PersonMapStop) =>
    stop.isAlternative ? stops.find((other) => other.type === stop.type && isPreferred(other)) : undefined;
  const orderOf = (stop: PersonMapStop) => ({ sortDate: stop.effectiveSortDate, state: factKind(stop.type) === 'state' ? stop.type : null });
  return stops
    .filter((stop) => !preferredOf(stop))
    .sort((a, b) => compareInLife(orderOf(a), orderOf(b)))
    .map((stop, index) => ({
      stop,
      // The undated come last, so a dated one's place among all is its place among the dated.
      number: stop.effectiveSortDate ? index + 1 : null,
      alternatives: stops.filter((other) => preferredOf(other) === stop),
    }));
}

/** What tells the point the stop is drawn at from the others. */
export function pinKey({ latitude, longitude }: PersonMapStop): string {
  return `${latitude},${longitude}`;
}

/** One pin for each point the rows are drawn at. The alternatives under a row have none. */
export function stopPins(rows: readonly StopRow[]): StopPin[] {
  const pins = new Map<string, StopPin>();
  for (const row of rows) {
    const key = pinKey(row.stop);
    const pin = pins.get(key);
    if (pin) {
      pin.rows.push(row);
    } else {
      pins.set(key, { key, point: row.stop, rows: [row] });
    }
  }
  return [...pins.values()];
}

/** What a pin has room for. */
const longestLabel = 7;

/** The numbers of the rows, as a pin shows them: "1–3, 5", or "1–3, …" when they are too many. Empty for undated ones alone. */
export function pinLabel(rows: readonly StopRow[]): string {
  const runs: [number, number][] = [];
  for (const { number } of rows) {
    const last = runs[runs.length - 1];
    if (number === null) {
      continue;
    }
    if (last && number === last[1] + 1) {
      last[1] = number;
    } else {
      runs.push([number, number]);
    }
  }
  const parts = runs.map(([from, to]) => (from === to ? `${from}` : `${from}–${to}`));
  const label = parts.join(', ');
  return label.length <= longestLabel ? label : `${parts[0]}, …`;
}

/** What the stop's fact is called, as on the person's page. */
export function stopTitle(stop: PersonMapStop): string {
  return ownedFactTitle({ type: stop.type, kind: factKind(stop.type) }, stop.isOwnFact);
}

/** The same with the row's number: "2. Residence". */
export function numberedTitle({ stop, number }: StopRow): string {
  return number === null ? stopTitle(stop) : `${number}. ${stopTitle(stop)}`;
}

/** The date of the stop, which a state is "as of", or null for an undated one. */
export function stopDate(stop: PersonMapStop): string | null {
  const date = stop.date ?? stop.recordDate;
  if (!date) {
    return null;
  }
  return factKind(stop.type) === 'state' ? `as of ${formatDate(date.normalized)}` : formatDate(date.normalized);
}

/** Where the fact took place, in the words of the places around it. */
function placeText({ untrusted }: PersonMapStop): string {
  return joinKnown([untrusted.placeName, untrusted.parentPath ?? null], ', ');
}

/** The same, and where the stop is drawn when that is another place. */
export function stopPlace(stop: PersonMapStop): string {
  return stop.isApproximate ? `${placeText(stop)}, drawn at ${stop.untrusted.mappedPlaceName}` : placeText(stop);
}

/** When and where the fact of a row took place, on one line. */
export function stopDetails({ stop }: StopRow): string {
  return joinKnown([stopDate(stop), stopPlace(stop)]);
}

/** When and where it took place by another account, which is not drawn. */
export function alternativeText(stop: PersonMapStop): string {
  return joinKnown([stopDate(stop), placeText(stop)], ', ');
}

/** Why the person has nothing to draw. */
export function nothingToDraw(name: string, unmappedFactCount: number): string {
  if (unmappedFactCount === 0) {
    return `No fact of ${name} has a place.`;
  }
  return `${countText(unmappedFactCount, 'fact')} of ${name} ${unmappedFactCount === 1 ? 'has' : 'have'} a place, but none with coordinates.`;
}
