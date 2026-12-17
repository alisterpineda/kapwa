import { TestBed } from '@angular/core/testing';
import { Keyboard } from './keyboard';

describe('Keyboard', () => {
  afterEach(() => {
    // The stand-ins are the navigator's own properties; deleting them uncovers the browser's.
    delete (navigator as unknown as Record<string, unknown>)['platform'];
    delete (navigator as unknown as Record<string, unknown>)['userAgentData'];
  });

  function on(platform: string, userAgentData?: { platform: string }): Keyboard {
    Object.defineProperty(navigator, 'platform', { value: platform, configurable: true });
    Object.defineProperty(navigator, 'userAgentData', { value: userAgentData, configurable: true });
    return TestBed.inject(Keyboard);
  }

  it('writes ⌘K on a Mac', () => {
    expect(on('MacIntel').shortcut('K')).toBe('⌘K');
  });

  it('names ⌘ as the modifier on a Mac and Ctrl elsewhere', () => {
    expect(on('MacIntel').modifier).toBe('⌘');
    TestBed.resetTestingModule();
    expect(on('Win32').modifier).toBe('Ctrl');
  });

  it('writes ⌘K on an iPad, whose keyboard has a Command key', () => {
    expect(on('iPad').shortcut('K')).toBe('⌘K');
  });

  it('writes Ctrl K on Windows and Linux', () => {
    expect(on('Win32').shortcut('K')).toBe('Ctrl K');
    TestBed.resetTestingModule();
    expect(on('Linux x86_64').shortcut('K')).toBe('Ctrl K');
  });

  it('asks userAgentData first, where the browser has it', () => {
    expect(on('MacIntel', { platform: 'Windows' }).shortcut('K')).toBe('Ctrl K');
    TestBed.resetTestingModule();
    expect(on('Win32', { platform: 'macOS' }).shortcut('K')).toBe('⌘K');
  });

  it('falls back to the platform when userAgentData leaves it blank', () => {
    expect(on('MacIntel', { platform: '' }).shortcut('K')).toBe('⌘K');
  });
});
