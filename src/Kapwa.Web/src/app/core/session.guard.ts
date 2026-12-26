import { isDevMode, inject } from '@angular/core';
import { CanActivateFn, Router, UrlTree } from '@angular/router';
import { BrowserLocation } from './browser-location';
import { pathOf } from './leaving';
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
 * The address the identity provider comes back to for a page of the app other than the one the browser is on. In dev
 * mode it is made absolute on the page's own origin, as `returnTarget` does.
 */
export function providerTarget(
  path: string,
  location: Pick<BrowserLocation, 'href'>,
  devMode: boolean,
): string {
  return returnTarget({ href: () => new URL(path, location.href()).href, path: () => path }, devMode);
}

/**
 * Pages that open without asking who the user is, so that signing in would leave the user on them: the sign-in page,
 * and the pages that say there is nothing to see.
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

/** Leaves for the identity provider. It never answers, so that the router does not move in the history meanwhile. */
function leaveToSignIn(location: BrowserLocation, target: string): Promise<never> {
  location.assign(signInUrl(target));
  return new Promise<never>(() => {});
}

/**
 * A guard that lets the page open when `allowed` says the session may, sends someone with no session to sign in, on
 * the app's own page while there is a shared password and at the identity provider while there is none, and
 * sends a signed-in user it does not allow to `elsewhere`. It asks the server who the user is only when that is not
 * remembered, or before it turns someone away, whose role may have been raised since. A page it lets open on what is
 * remembered opens at once, so nothing can be typed in a dialog between the question about it and its closing. The
 * server checks every request itself, so a remembered role that is out of date never shows more than the user may see.
 * Such a page could not be loaded, and `OpenPage` checks it again, or, while public access is on, shows what the public
 * sees. On the way to the identity provider the guard never answers: the router puts a refused Back right by moving in
 * the history, which could cancel the redirect.
 */
function guardBy(allowed: (session: SessionService) => boolean, elsewhere: string): CanActivateFn {
  return (_route, state) => {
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
      if (user) {
        return router.parseUrl(elsewhere);
      }
      if (session.sharedPasswords()) {
        return router.createUrlTree(['/sign-in'], { queryParams: { returnUrl: state.url } });
      }
      return leaveToSignIn(location, returnTarget(location, isDevMode()));
    });
  };
}

/**
 * For the sign-in page: someone with a session goes on to the page it would have led to, and someone with none leaves
 * for the identity provider while there is no shared password to type.
 */
export const signInGuard: CanActivateFn = (route) => {
  const session = inject(SessionService);
  const location = inject(BrowserLocation);
  const router = inject(Router);
  const path = safeReturnPath(route.queryParamMap.get('returnUrl'));
  return session.load().then((user): boolean | UrlTree | Promise<never> => {
    if (user) {
      return router.parseUrl(path);
    }
    // The browser is still on the page before while a guard runs, so the target comes from `returnUrl`.
    return session.sharedPasswords() || leaveToSignIn(location, providerTarget(path, location, isDevMode()));
  });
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
