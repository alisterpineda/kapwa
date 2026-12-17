import { EnvironmentProviders, Injectable, inject, provideAppInitializer, signal } from '@angular/core';
import { readPreference, writePreference } from './preferences';

/** How the app's colours are chosen: `auto` follows the operating system's light or dark setting. */
export type ThemeChoice = 'auto' | 'light' | 'dark';

/** The choices, in the order they are offered, with what each is called. */
export const themeChoices: readonly { value: ThemeChoice; label: string }[] = [
  { value: 'auto', label: 'Auto' },
  { value: 'light', label: 'Light' },
  { value: 'dark', label: 'Dark' },
];

/** `value` as a theme choice, or undefined when it is not one. */
export function asThemeChoice(value: unknown): ThemeChoice | undefined {
  return themeChoices.find((choice) => choice.value === value)?.value;
}

const storageKey = 'kapwa.theme';

/**
 * Keeps the `dark` class on the root element in step with the theme chosen: light, dark, or on auto
 * the operating system's setting, which it follows when that changes. The theme's dark values apply
 * under that class. The choice is kept in this browser.
 */
@Injectable({ providedIn: 'root' })
export class AppTheme {
  private readonly chosen = signal<ThemeChoice>('auto');
  private readonly shownDark = signal(false);
  private systemIsDark = false;

  /** The theme chosen. */
  readonly choice = this.chosen.asReadonly();

  /** Whether the app is shown dark: chosen so, or on auto with the operating system set to dark. */
  readonly dark = this.shownDark.asReadonly();

  start(): void {
    this.chosen.set(asThemeChoice(readPreference(storageKey)) ?? 'auto');
    // Some browsers, and the test environment, cannot report the system's setting.
    if (typeof window !== 'undefined' && typeof window.matchMedia === 'function') {
      const system = window.matchMedia('(prefers-color-scheme: dark)');
      this.systemIsDark = system.matches;
      system.addEventListener('change', (event) => {
        this.systemIsDark = event.matches;
        this.apply();
      });
    }
    this.apply();
  }

  /** Shows the app in `choice` and keeps it for the next visit. */
  choose(choice: ThemeChoice): void {
    this.chosen.set(choice);
    writePreference(storageKey, choice);
    this.apply();
  }

  private apply(): void {
    const choice = this.chosen();
    const dark = choice === 'auto' ? this.systemIsDark : choice === 'dark';
    this.shownDark.set(dark);
    document.documentElement.classList.toggle('dark', dark);
  }
}

/** Starts the app's theme before the first page is drawn. */
export function provideAppTheme(): EnvironmentProviders {
  return provideAppInitializer(() => inject(AppTheme).start());
}
