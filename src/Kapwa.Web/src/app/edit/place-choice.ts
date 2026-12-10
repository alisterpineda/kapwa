import { Observable, forkJoin, map, of } from 'rxjs';

/**
 * A place chosen in a form: one the tree holds, or new places to create when the form saves, top first, the first
 * inside an existing place or at the top. `parentNames` are the names of the places above it, nearest first, when
 * they are known.
 */
export type PlaceChoice =
  | { kind: 'place'; id: string; name: string; parentNames: string[]; writtenAs?: string | null }
  | { kind: 'new'; parentPlaceId: string | null; parentNames: string[]; names: string[] };

/** The choice of a place the tree holds, with the other name it was found by, when it was. */
export function existingPlace(id: string, name: string, parentNames: string[] = [], writtenAs: string | null = null): PlaceChoice {
  return writtenAs ? { kind: 'place', id, name, parentNames, writtenAs } : { kind: 'place', id, name, parentNames };
}

/** The name of the place chosen: for new places, the last and most specific of them. */
export function placeName(choice: PlaceChoice): string {
  return choice.kind === 'place' ? choice.name : choice.names[choice.names.length - 1];
}

/** The names of the places above the one chosen, nearest first, including any still to be created. */
export function placeParentNames(choice: PlaceChoice): string[] {
  return choice.kind === 'place' ? choice.parentNames : [...choice.names.slice(0, -1).reverse(), ...choice.parentNames];
}

/** The places above the one chosen, nearest first, as a line, with the ones still to be created marked. */
export function placePath(choice: PlaceChoice): string {
  const newAbove = choice.kind === 'new' ? choice.names.length - 1 : 0;
  return placeParentNames(choice)
    .map((name, i) => (i < newAbove ? `${name} (new)` : name))
    .join(', ');
}

/** Creates new places: one inside the next, top first, the first inside the parent given or at the top. */
export type CreatePlaces = (names: string[], parentPlaceId: string | null) => Observable<{ id: string }>;

/** The choice as a place the tree holds, creating it first when it is new. */
export function resolvePlace(choice: PlaceChoice | null, create: CreatePlaces): Observable<PlaceChoice | null> {
  if (choice === null || choice.kind === 'place') {
    return of(choice);
  }
  return create(choice.names, choice.parentPlaceId).pipe(map(({ id }) => existingPlace(id, placeName(choice), placeParentNames(choice))));
}

/**
 * Each of these choices as a place the tree holds, in the same order. New ones that are the same places are created
 * once, so two lines that typed "Tinago, Jandig" get one Tinago.
 */
export function resolvePlaces(choices: (PlaceChoice | null)[], create: CreatePlaces): Observable<(PlaceChoice | null)[]> {
  const key = (choice: PlaceChoice) => JSON.stringify([choice.kind === 'new' ? choice.parentPlaceId : null, choice.kind === 'new' ? choice.names : []]);
  const distinct = new Map<string, PlaceChoice>();
  for (const choice of choices) {
    if (choice?.kind === 'new') {
      distinct.set(key(choice), choice);
    }
  }
  if (distinct.size === 0) {
    return of(choices);
  }
  const keys = [...distinct.keys()];
  return forkJoin(keys.map((k) => resolvePlace(distinct.get(k)!, create))).pipe(
    map((created) => {
      const byKey = new Map(keys.map((k, i) => [k, created[i]]));
      return choices.map((choice) => (choice?.kind === 'new' ? byKey.get(key(choice))! : choice));
    }),
  );
}
