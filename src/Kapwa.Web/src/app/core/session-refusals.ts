import { Dialog } from '@angular/cdk/dialog';
import { HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { EnvironmentInjector, Injectable, inject, runInInjectionContext } from '@angular/core';
import { CanActivateFn, Router, UrlTree } from '@angular/router';
import { tap } from 'rxjs';
import { openRoute } from './open-route';
import { SessionService } from './session.service';

/** The page that is open, checked again when it could not be loaded. */
@Injectable({ providedIn: 'root' })
export class OpenPage {
  private readonly injector = inject(EnvironmentInjector);
  private readonly router = inject(Router);
  private readonly dialogs = inject(Dialog);
  private readonly session = inject(SessionService);
  /** A page can have several parts that could not be loaded, each of which asks. */
  private checking = false;

  /**
   * For a page, or a list, that could not be loaded: when the server may have refused it, runs the page's own guards
   * again, which send whoever may no longer see it where opening it now would. With a dialog or a sheet open it does
   * nothing, since the user may be typing in it.
   */
  async checkAfterFailure(): Promise<void> {
    if (this.checking || this.session.remembered || this.dialogs.openDialogs.length > 0) {
      return;
    }
    this.checking = true;
    try {
      const state = this.router.routerState.snapshot;
      const route = openRoute(state);
      for (const guard of (route.routeConfig?.canActivate ?? []) as CanActivateFn[]) {
        const answer = await runInInjectionContext(this.injector, () => guard(route, state));
        // The user may have gone to another page meanwhile, or be on the way to one, whose own guard decides.
        const stayed = this.router.routerState.snapshot === state && this.router.currentNavigation() === null;
        if (answer instanceof UrlTree && stayed) {
          await this.router.navigateByUrl(answer);
          return;
        }
      }
    } catch {
      // Who the user is could not be asked. The page says itself that it could not be loaded.
    } finally {
      this.checking = false;
    }
  }
}

/**
 * Notices when the server refuses a request, since the session has ended or the user's role was lowered, and has who
 * they are asked again by the next page opened, or at once by a page that the refusal left with nothing to show. Until
 * then the page stays as it is, so that a refused save or lookup loses nothing that was typed.
 */
export const sessionRefusals: HttpInterceptorFn = (request, next) => {
  const injector = inject(EnvironmentInjector);
  return next(request).pipe(
    tap({
      error: (error: unknown) => {
        const refused = error instanceof HttpErrorResponse && (error.status === 401 || error.status === 403);
        // The session's own requests are how it learns that there is none.
        if (refused && !request.url.startsWith('/api/auth/')) {
          injector.get(SessionService).forget();
        }
      },
    }),
  );
};
