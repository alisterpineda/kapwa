import { isDevMode, inject } from '@angular/core';
import { CanActivateFn } from '@angular/router';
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

export const sessionGuard: CanActivateFn = async () => {
  const session = inject(SessionService);
  const location = inject(BrowserLocation);
  if (await session.load()) {
    return true;
  }
  location.assign(signInUrl(returnTarget(location, isDevMode())));
  return false;
};
