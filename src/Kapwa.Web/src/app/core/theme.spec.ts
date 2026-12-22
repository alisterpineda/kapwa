import { ApplicationInitStatus } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { AppTheme, provideAppTheme } from './theme';

describe('provideAppTheme', () => {
  const original = Object.getOwnPropertyDescriptor(window, 'matchMedia');

  afterEach(() => {
    document.documentElement.classList.remove('dark');
    document.head.querySelectorAll('meta[name="theme-color"]').forEach((tag) => tag.remove());
    window.localStorage.clear();
    if (original) {
      Object.defineProperty(window, 'matchMedia', original);
    } else {
      delete (window as unknown as Record<string, unknown>)['matchMedia'];
    }
  });

  async function initialise(): Promise<void> {
    TestBed.configureTestingModule({ providers: [provideAppTheme()] });
    await TestBed.inject(ApplicationInitStatus).donePromise;
  }

  it('shows dark when the system is dark and follows a change', async () => {
    const listeners: ((event: { matches: boolean }) => void)[] = [];
    const matchMedia = vi.fn((query: string) => ({
      matches: true,
      media: query,
      addEventListener: (type: string, listener: (event: { matches: boolean }) => void) => {
        if (type === 'change') {
          listeners.push(listener);
        }
      },
    }));
    Object.defineProperty(window, 'matchMedia', { value: matchMedia, configurable: true });

    await initialise();

    expect(matchMedia).toHaveBeenCalledWith('(prefers-color-scheme: dark)');
    expect(document.documentElement.classList.contains('dark')).toBe(true);

    expect(listeners).toHaveLength(1);
    listeners[0]({ matches: false });
    expect(document.documentElement.classList.contains('dark')).toBe(false);

    listeners[0]({ matches: true });
    expect(document.documentElement.classList.contains('dark')).toBe(true);
  });

  it('shows light when the system is light', async () => {
    document.documentElement.classList.add('dark');
    Object.defineProperty(window, 'matchMedia', {
      value: () => ({ matches: false, addEventListener: () => undefined }),
      configurable: true,
    });

    await initialise();

    expect(document.documentElement.classList.contains('dark')).toBe(false);
  });

  it('does nothing when the browser cannot report the setting', async () => {
    delete (window as unknown as Record<string, unknown>)['matchMedia'];
    Object.defineProperty(window, 'matchMedia', { value: undefined, configurable: true });

    await expect(initialise()).resolves.toBeUndefined();

    expect(document.documentElement.classList.contains('dark')).toBe(false);
  });

  it('shows the theme chosen whatever the system says, and keeps it for the next visit', async () => {
    Object.defineProperty(window, 'matchMedia', {
      value: () => ({ matches: false, addEventListener: () => undefined }),
      configurable: true,
    });
    await initialise();
    const theme = TestBed.inject(AppTheme);
    expect(theme.choice()).toBe('auto');

    theme.choose('dark');
    expect(document.documentElement.classList.contains('dark')).toBe(true);
    expect(theme.choice()).toBe('dark');

    TestBed.resetTestingModule();
    document.documentElement.classList.remove('dark');
    await initialise();
    expect(TestBed.inject(AppTheme).choice()).toBe('dark');
    expect(document.documentElement.classList.contains('dark')).toBe(true);

    TestBed.inject(AppTheme).choose('auto');
    expect(document.documentElement.classList.contains('dark')).toBe(false);
  });

  it('keeps the theme colour in step with the theme shown', async () => {
    for (const [content, scheme] of [
      ['#ffffff', 'light'],
      ['#0c0a09', 'dark'],
    ]) {
      const tag = document.createElement('meta');
      tag.name = 'theme-color';
      tag.content = content;
      tag.media = `(prefers-color-scheme: ${scheme})`;
      document.head.append(tag);
    }
    const themeColours = () =>
      [...document.head.querySelectorAll<HTMLMetaElement>('meta[name="theme-color"]')].map((tag) => tag.content);
    let systemChanges: (event: { matches: boolean }) => void = () => undefined;
    Object.defineProperty(window, 'matchMedia', {
      value: () => ({
        matches: false,
        addEventListener: (_type: string, listener: typeof systemChanges) => (systemChanges = listener),
      }),
      configurable: true,
    });

    await initialise();
    expect(themeColours()).toEqual(['#ffffff', '#ffffff']);

    const theme = TestBed.inject(AppTheme);
    theme.choose('dark');
    expect(themeColours()).toEqual(['#0c0a09', '#0c0a09']);

    theme.choose('auto');
    expect(themeColours()).toEqual(['#ffffff', '#ffffff']);

    systemChanges({ matches: true });
    expect(themeColours()).toEqual(['#0c0a09', '#0c0a09']);
  });
});
