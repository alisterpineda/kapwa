import { EnvironmentProviders, provideAppInitializer } from '@angular/core';

/**
 * Shows the app in light or dark to match the operating system's setting, and follows it when it
 * changes. The theme's dark values apply under a `dark` class on the root element.
 */
export function provideSystemTheme(): EnvironmentProviders {
  return provideAppInitializer(() => {
    if (typeof window === 'undefined' || typeof window.matchMedia !== 'function') {
      return;
    }
    const query = window.matchMedia('(prefers-color-scheme: dark)');
    const apply = (dark: boolean): void => {
      document.documentElement.classList.toggle('dark', dark);
    };
    apply(query.matches);
    query.addEventListener('change', (event) => apply(event.matches));
  });
}
