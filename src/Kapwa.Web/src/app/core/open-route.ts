import { ActivatedRouteSnapshot, RouterStateSnapshot } from '@angular/router';

/** The route of the page that is open: the deepest one, below the frames it may be drawn in. */
export function openRoute(state: RouterStateSnapshot): ActivatedRouteSnapshot {
  let route = state.root;
  while (route.firstChild) {
    route = route.firstChild;
  }
  return route;
}
