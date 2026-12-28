import { TestBed } from '@angular/core/testing';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { AppTheme } from '../core/theme';
import { avatarMarble } from './avatar-marble';
import { PersonAvatar } from './person-avatar';

describe('avatarMarble', () => {
  it('is deterministic for the same personId and theme', () => {
    const id = '01a2bd5b-6e7a-788b-9185-e93a4d6f660c';
    expect(avatarMarble(id, false)).toEqual(avatarMarble(id, false));
    expect(avatarMarble(id, true)).toEqual(avatarMarble(id, true));
  });

  it('produces distinct backdrops for different personIds', () => {
    const a = avatarMarble('01a2bd5b-6e7a-788b-9185-e93a4d6f660c', false);
    const b = avatarMarble('0195c812-3f41-7b02-a419-7c82e10944b1', false);
    expect(a).not.toEqual(b);
  });

  it('spreads sequential personIds across multiple palettes', () => {
    const bases = new Set(Array.from({ length: 12 }, (_, i) => avatarMarble(`0195c812-3f41-7b02-a419-7c82e10944b${i}`, false).base));
    expect(bases.size).toBeGreaterThanOrEqual(5);
  });

  it('switches palette between light and dark themes while keeping pool geometry stable', () => {
    const id = '01a2bd5b-6e7a-788b-9185-e93a4d6f660c';
    const light = avatarMarble(id, false);
    const dark = avatarMarble(id, true);
    expect(light.base).not.toBe(dark.base);
    expect(light.ink).not.toBe(dark.ink);
    expect(light.pools.map((p) => [p.cx, p.cy, p.r])).toEqual(dark.pools.map((p) => [p.cx, p.cy, p.r]));
  });
});

describe('PersonAvatar', () => {
  beforeEach(() => {
    TestBed.configureTestingModule({ imports: [PersonAvatar] });
  });

  afterEach(() => {
    document.documentElement.classList.remove('dark');
    window.localStorage.clear();
  });

  it('renders a deterministic marble SVG with initials when no photo is set', () => {
    const fixture = TestBed.createComponent(PersonAvatar);
    fixture.componentRef.setInput('personId', '01a2bd5b-6e7a-788b-9185-e93a4d6f660c');
    fixture.componentRef.setInput('name', 'Maria Santos');
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('img')).toBeNull();
    expect(el.querySelector('[data-slot="avatar-fallback"]')?.textContent?.trim()).toBe('MS');
    expect(el.querySelectorAll('svg radialGradient').length).toBe(3);
  });

  it('renders ? for unnamed people', () => {
    const fixture = TestBed.createComponent(PersonAvatar);
    fixture.componentRef.setInput('personId', '01a2bd5b-6e7a-788b-9185-e93a4d6f660c');
    fixture.componentRef.setInput('name', 'Unnamed person');
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('[data-slot="avatar-fallback"]')?.textContent?.trim()).toBe('?');
  });

  it('renders the photo image when photoKey is present', () => {
    const fixture = TestBed.createComponent(PersonAvatar);
    fixture.componentRef.setInput('personId', 'p1');
    fixture.componentRef.setInput('photoKey', 'k1');
    fixture.componentRef.setInput('name', 'Maria Santos');
    fixture.componentRef.setInput('alt', 'Photo of Maria Santos');
    fixture.detectChanges();

    const img = (fixture.nativeElement as HTMLElement).querySelector('img');
    expect(img?.getAttribute('src')).toBe('/api/persons/p1/photo/k1');
    expect(img?.getAttribute('alt')).toBe('Photo of Maria Santos');
    expect((fixture.nativeElement as HTMLElement).querySelector('[data-slot="avatar"]')?.getAttribute('aria-hidden')).toBeNull();
    expect((fixture.nativeElement as HTMLElement).querySelector('[data-slot="avatar-fallback"]')?.getAttribute('aria-hidden')).toBe('true');
  });

  it('hides decorative fallback initials from screen readers even when alt is set without a photo', () => {
    const fixture = TestBed.createComponent(PersonAvatar);
    fixture.componentRef.setInput('personId', 'p1');
    fixture.componentRef.setInput('name', 'Maria Santos');
    fixture.componentRef.setInput('alt', 'Photo of Maria Santos');
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('[data-slot="avatar"]')?.getAttribute('aria-hidden')).toBe('true');
    expect(el.querySelector('[data-slot="avatar-fallback"]')?.getAttribute('aria-hidden')).toBe('true');
  });

  it('gives each instance unique SVG gradient IDs even for the same personId', () => {
    const f1 = TestBed.createComponent(PersonAvatar);
    const f2 = TestBed.createComponent(PersonAvatar);
    for (const f of [f1, f2]) {
      f.componentRef.setInput('personId', 'same-person');
      f.componentRef.setInput('name', 'Maria Santos');
    }
    f1.detectChanges();
    f2.detectChanges();

    const id1 = (f1.nativeElement as HTMLElement).querySelector('radialGradient')?.getAttribute('id');
    const id2 = (f2.nativeElement as HTMLElement).querySelector('radialGradient')?.getAttribute('id');
    expect(id1).toBeTruthy();
    expect(id2).toBeTruthy();
    expect(id1).not.toBe(id2);
  });

  it('updates marble colours when the theme changes', () => {
    const theme = TestBed.inject(AppTheme);
    theme.choose('light');

    const fixture = TestBed.createComponent(PersonAvatar);
    fixture.componentRef.setInput('personId', '01a2bd5b-6e7a-788b-9185-e93a4d6f660c');
    fixture.componentRef.setInput('name', 'Maria Santos');
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    const lightFill = el.querySelector('svg rect')?.getAttribute('fill');

    theme.choose('dark');
    fixture.detectChanges();

    const darkFill = el.querySelector('svg rect')?.getAttribute('fill');
    expect(darkFill).not.toBe(lightFill);
  });
});
