import { provideHttpClient, withXhr } from '@angular/common/http';
import { ApplicationConfig, provideBrowserGlobalErrorListeners } from '@angular/core';
import { provideRouter, withInMemoryScrolling } from '@angular/router';
import { provideSpartanHlm } from '@spartan-ng/helm/utils';
import { routes } from './app.routes';
import { provideAppTheme } from './core/theme';

export const appConfig: ApplicationConfig = {
  providers: [
    provideBrowserGlobalErrorListeners(),
    // Keeps the toaster above dialogs and sheets, which Angular 21's overlays would otherwise draw over it.
    provideSpartanHlm(),
    provideHttpClient(withXhr()),
    provideAppTheme(),
    provideRouter(routes, withInMemoryScrolling({ anchorScrolling: 'enabled' })),
  ]
};
