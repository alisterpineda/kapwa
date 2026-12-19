import { provideHttpClient, withXhr } from '@angular/common/http';
import { ApplicationConfig, inject, provideAppInitializer, provideBrowserGlobalErrorListeners } from '@angular/core';
import { provideRouter, withInMemoryScrolling } from '@angular/router';
import { provideSpartanHlm } from '@spartan-ng/helm/utils';
import { routes } from './app.routes';
import { Site } from './core/site';
import { provideAppTheme } from './core/theme';

export const appConfig: ApplicationConfig = {
  providers: [
    provideBrowserGlobalErrorListeners(),
    // Keeps the toaster above dialogs and sheets, which Angular 21's overlays would otherwise draw over it.
    provideSpartanHlm(),
    provideHttpClient(withXhr()),
    provideAppTheme(),
    // The site's name is asked for before the app draws, so the sidebar and the tab never show another.
    provideAppInitializer(() => inject(Site).load()),
    provideRouter(routes, withInMemoryScrolling({ anchorScrolling: 'enabled' })),
  ]
};
