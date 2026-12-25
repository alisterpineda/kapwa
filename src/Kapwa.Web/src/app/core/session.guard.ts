import { isDevMode, inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { BrowserLocation } from './browser-location';
import { SessionService } from './session.service';

/**
 * Where the identity provider should send the browser back to. In dev mode the dev
 * server and the API are different origins, so the absolute page URL is needed;
 * otherwise the local path keeps a deep link working on a deployment.
 */
export function returnTarget(
  location: Pick<BrowserLocation, 'href' | 'path'>,
  devMode: boolean,
): string {
  return devMode ? location.href() : location.path();
}

/** The address that starts a sign-in and comes back to `target` afterwards. */
export function signInUrl(target: string): string {
  return '/api/auth/login?returnUrl=' + encodeURIComponent(target);
}

/**
 * A guard that lets the page open when `allowed` says the session may, sends someone with no session to sign in, and
 * sends a signed-in user it does not allow to `elsewhere`. It asks the server who the user is only when that is not
 * remembered, or before it turns someone away, whose role may have been raised since. A page it lets open on what is
 * remembered opens at once, so nothing can be typed in a dialog between the question about it and its closing. The
 * server checks every request itself, so a remembered role that is out of date never shows more than the user may see.
 * Such a page could not be loaded, and `OpenPage` checks it again, or, while public access is on, shows what the public
 * sees. On the way to sign in the guard never answers: the router puts a refused Back right by moving in the history,
 * which could cancel the redirect.
 */
function guardBy(allowed: (session: SessionService) => boolean, elsewhere: string): CanActivateFn {
  return () => {
    const session = inject(SessionService);
    const location = inject(BrowserLocation);
    const router = inject(Router);
    if (session.remembered && allowed(session)) {
      return true;
    }
    return session.load().then((user) => {
      if (allowed(session)) {
        return true;
      }
      if (!user) {
        location.assign(signInUrl(returnTarget(location, isDevMode())));
        return new Promise<never>(() => {});
      }
      return router.parseUrl(elsewhere);
    });
  };
}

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
