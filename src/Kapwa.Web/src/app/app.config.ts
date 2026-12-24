import { provideHttpClient, withInterceptors, withXhr } from '@angular/common/http';
import { ApplicationConfig, inject, provideAppInitializer, provideBrowserGlobalErrorListeners } from '@angular/core';
import { provideRouter, withInMemoryScrolling, withNavigationErrorHandler, withRouterConfig } from '@angular/router';
import { provideSpartanHlm } from '@spartan-ng/helm/utils';
import { routes } from './app.routes';
import { AppUpdate } from './core/app-update';
import { dialogDefaults, routerOptions } from './core/leaving';
import { navigationFailed } from './core/navigation-failed';
import { sessionRefusals } from './core/session-refusals';
import { Site } from './core/site';
import { provideAppTheme } from './core/theme';

export const appConfig: ApplicationConfig = {
  providers: [
    provideBrowserGlobalErrorListeners(),
    // Keeps the toaster above dialogs and sheets, which Angular 21's overlays would otherwise draw over it.
    provideSpartanHlm(),
    provideHttpClient(withXhr(), withInterceptors([sessionRefusals])),
    provideAppTheme(),
    // The site's name is asked for before the app draws, so the sidebar and the tab never show another.
    provideAppInitializer(() => inject(Site).load()),
    provideAppInitializer(() => inject(AppUpdate).start()),
    provideRouter(
      routes,
      withInMemoryScrolling({ anchorScrolling: 'enabled' }),
      withNavigationErrorHandler(navigationFailed),
      withRouterConfig(routerOptions),
    ),
    dialogDefaults,
  ]
};
