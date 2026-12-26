import { inject } from '@angular/core';
import { CanActivateFn, Router, UrlTree } from '@angular/router';
import { BrowserLocation } from './browser-location';
import { pathOf } from './leaving';
import { SessionService } from './session.service';

/** The address that starts a sign-in and comes back to `target` afterwards. */
export function signInUrl(target: string): string {
  return '/api/auth/login?returnUrl=' + encodeURIComponent(target);
}

/**
 * Where the identity provider should send the browser back to for a page of the app. In dev mode the dev server and the
 * API are different origins, so the URL is made absolute on the origin of the page the browser is on; otherwise the
 * local path keeps a deep link working on a deployment.
 */
export function providerTarget(
  path: string,
  location: Pick<BrowserLocation, 'href'>,
  devMode: boolean,
): string {
  return devMode ? new URL(path, location.href()).href : path;
}

/**
 * Pages that signing in would leave the user on: the sign-in page, its old signed-out address, which redirects to it, and
 * the page that says there is nothing to see yet. The sign-in page is already open when a password is taken, so a path
 * that leads back to it would not run its guard again.
 */
const deadEnds = ['/sign-in', '/signed-out', '/waiting'];

/**
 * The page to go to after signing in: `returnUrl` when it is a path inside the app that leads somewhere, and `/`
 * otherwise. A path that starts with `//` or `/\` names another host to a browser, which also drops control characters
 * before it reads an address.
 */
export function safeReturnPath(returnUrl: string | null): string {
  if (!returnUrl || !/^\/(?![/\\])/.test(returnUrl) || /[\u0000-\u001f\u007f-\u009f]/.test(returnUrl)) {
    return '/';
  }
  return deadEnds.includes(pathOf(returnUrl)) ? '/' : returnUrl;
}

/**
 * A guard that lets the page open when `allowed` says the session may, sends someone with no session to the sign-in
 * page, which leads back to the page asked for, and sends a signed-in user it does not allow to `elsewhere`. It asks
 * the server who the user is only when that is not remembered, or before it turns someone away, whose role may have
 * been raised since. A page it lets open on what is remembered opens at once, so nothing can be typed in a dialog
 * between the question about it and its closing. The server checks every request itself, so a remembered role that is
 * out of date never shows more than the user may see. Such a page could not be loaded, and `OpenPage` checks it again,
 * or, while public access is on, shows what the public sees.
 */
function guardBy(allowed: (session: SessionService) => boolean, elsewhere: string): CanActivateFn {
  return (_route, state) => {
    const session = inject(SessionService);
    const router = inject(Router);
    if (session.remembered && allowed(session)) {
      return true;
    }
    return session.load().then((user) => {
      if (allowed(session)) {
        return true;
      }
      if (user) {
        return router.parseUrl(elsewhere);
      }
      return router.createUrlTree(['/sign-in'], { queryParams: { returnUrl: state.url } });
    });
  };
}

/** For the sign-in page: someone with a session goes on to the page it would have led to. */
export const signInGuard: CanActivateFn = (route) => {
  const session = inject(SessionService);
  const router = inject(Router);
  const path = safeReturnPath(route.queryParamMap.get('returnUrl'));
  return session.load().then((user): boolean | UrlTree => (user ? router.parseUrl(path) : true));
};

/** For a page that reads the tree; a user with no role to read with waits for an admin. */
export const readGuard = guardBy((session) => session.canRead(), '/waiting');

/**
 * For a page about the signed-in user's own settings, which someone with no session has none of, even while public access is on; a
 * user with no role to read with waits for an admin.
 */
export const signedInGuard = guardBy((session) => session.user() !== null && session.canRead(), '/waiting');

/** For a page that adds a record; a user who only reads goes to the start page. */
export const editGuard = guardBy((session) => session.canEdit(), '/');

/** For a page about what only a full reader is told; a guest or the public goes to the start page. */
export const fullReadGuard = guardBy((session) => session.readsAll(), '/');

/** For an admin's page; any other user goes to the start page. */
export const adminGuard = guardBy((session) => session.isAdmin(), '/');
