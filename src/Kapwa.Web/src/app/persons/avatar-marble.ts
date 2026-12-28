/** One soft radial colour pool in a person's deterministic marble avatar. */
export interface MarblePool {
  cx: number;
  cy: number;
  r: number;
  color: string;
  opacity: number;
}

/** The deterministic marble backdrop and ink colour for a person without a photo. */
export interface AvatarMarble {
  base: string;
  pools: readonly [MarblePool, MarblePool, MarblePool];
  ink: string;
}

interface Palette {
  /** Light-theme base, two marble pool tones and dark-tinted initials ink. */
  light: { base: string; primary: string; secondary: string; ink: string };
  /** Dark-theme base, two marble pool tones and light-tinted initials ink. */
  dark: { base: string; primary: string; secondary: string; ink: string };
}

/**
 * Twelve evenly spaced hues around the colour wheel, tuned to Kapwa's light and dark themes.
 * Ordered by hue so secondary pools can pick a contrasting (90°–150° away) partner without muddying.
 */
const palettes: readonly Palette[] = [
  // 0: Rose / crimson
  {
    light: { base: '#fde4ea', primary: '#f48ea8', secondary: '#f9b3c4', ink: '#5e1128' },
    dark: { base: '#341520', primary: '#b83258', secondary: '#9a2c5a', ink: '#ffe0e8' },
  },
  // 1: Coral / vermilion
  {
    light: { base: '#fee8e1', primary: '#f6987a', secondary: '#fab99d', ink: '#631f0c' },
    dark: { base: '#351a14', primary: '#bc4726', secondary: '#a43b2a', ink: '#ffe2d8' },
  },
  // 2: Tangerine / apricot
  {
    light: { base: '#feefe0', primary: '#f4ae68', secondary: '#f8ca8a', ink: '#5c2d06' },
    dark: { base: '#332011', primary: '#b36216', secondary: '#9e561c', ink: '#ffe8d1' },
  },
  // 3: Amber / honey
  {
    light: { base: '#fbf4d8', primary: '#e9c858', secondary: '#f2da7d', ink: '#4a3a04' },
    dark: { base: '#2e2711', primary: '#9c7d14', secondary: '#8a6c18', ink: '#fbf2c4' },
  },
  // 4: Chartreuse / olive-lime
  {
    light: { base: '#eff6d8', primary: '#b7d968', secondary: '#cfe58c', ink: '#2d4508' },
    dark: { base: '#212b12', primary: '#63851d', secondary: '#527524', ink: '#ebf5c6' },
  },
  // 5: Emerald / moss
  {
    light: { base: '#dff5e5', primary: '#7ad498', secondary: '#a2e2b6', ink: '#0d4522' },
    dark: { base: '#132b1c', primary: '#25874c', secondary: '#267856', ink: '#d6f7e0' },
  },
  // 6: Teal / seafoam
  {
    light: { base: '#dcf5f0', primary: '#6ad4c2', secondary: '#96e2d6', ink: '#0a433b' },
    dark: { base: '#112c28', primary: '#1b8577', secondary: '#207582', ink: '#d1f7f0' },
  },
  // 7: Cyan / lagoon
  {
    light: { base: '#ddf2fb', primary: '#70c8ed', secondary: '#9bd8f4', ink: '#0b3c58' },
    dark: { base: '#122735', primary: '#1c7ca6', secondary: '#256c9e', ink: '#d4f0fc' },
  },
  // 8: Cobalt / sky
  {
    light: { base: '#e2ecfe', primary: '#83aef7', secondary: '#a8c6fa', ink: '#122f66' },
    dark: { base: '#15223b', primary: '#2b61bd', secondary: '#3b56b3', ink: '#dae7ff' },
  },
  // 9: Indigo / periwinkle
  {
    light: { base: '#eae6fe', primary: '#a294f7', secondary: '#bfb4fa', ink: '#281d66' },
    dark: { base: '#1e1a3a', primary: '#5444b8', secondary: '#6640ad', ink: '#e4dfff' },
  },
  // 10: Ube / violet (Kapwa primary)
  {
    light: { base: '#f1e4fc', primary: '#c18ef5', secondary: '#d7b0f9', ink: '#3b1663' },
    dark: { base: '#271738', primary: '#7638b5', secondary: '#8b38a3', ink: '#f0e2ff' },
  },
  // 11: Orchid / berry
  {
    light: { base: '#fae4f5', primary: '#e88fd6', secondary: '#f2b2e4', ink: '#57134a' },
    dark: { base: '#31152c', primary: '#a6348e', secondary: '#b03472', ink: '#fce0f6' },
  },
];

/** Offsets on the 12-hue wheel (90°–150° away in either direction) for crisp two-tone contrast. */
const contrastOffsets = [3, 4, 5, 7, 8, 9] as const;

/** FNV-1a 32-bit hash with Murmur3 finalizer so even 1-character-different IDs avalanche across all bits. */
function hashString(text: string): number {
  let hash = 2166136261 >>> 0;
  for (let i = 0; i < text.length; i++) {
    hash ^= text.charCodeAt(i);
    hash = Math.imul(hash, 16777619) >>> 0;
  }
  hash ^= hash >>> 16;
  hash = Math.imul(hash, 0x85ebca6b) >>> 0;
  hash ^= hash >>> 13;
  hash = Math.imul(hash, 0xc2b2ae35) >>> 0;
  return (hash ^ (hash >>> 16)) >>> 0;
}

/** Deterministic PRNG in [0, 1) from a 32-bit seed. */
function mulberry32(seed: number): () => number {
  let state = seed >>> 0;
  return () => {
    state |= 0;
    state = (state + 0x6d2b79f5) | 0;
    let t = Math.imul(state ^ (state >>> 15), 1 | state);
    t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}

/**
 * Generates a deterministic soft marble backdrop and high-contrast ink colour from `personId`.
 * Seeding on the ID ensures two people with the same name get distinct avatars that stay stable if their name is edited.
 */
export function avatarMarble(personId: string, dark: boolean): AvatarMarble {
  const rand = mulberry32(hashString(personId));
  const primaryIndex = Math.floor(rand() * palettes.length);
  const offset = contrastOffsets[Math.floor(rand() * contrastOffsets.length)];
  const secondaryIndex = (primaryIndex + offset) % palettes.length;

  const first = dark ? palettes[primaryIndex].dark : palettes[primaryIndex].light;
  const second = dark ? palettes[secondaryIndex].dark : palettes[secondaryIndex].light;

  const angle = rand() * Math.PI * 2;
  const spread = (a: number, dist: number) => ({
    cx: Math.round(50 + Math.cos(a) * dist),
    cy: Math.round(50 + Math.sin(a) * dist),
  });

  const p1 = spread(angle, 32 + rand() * 14);
  const p2 = spread(angle + Math.PI + (rand() - 0.5) * 0.7, 32 + rand() * 14);
  const side = rand() < 0.5 ? 1 : -1;
  const p3 = spread(angle + side * (Math.PI / 2) + (rand() - 0.5) * 0.5, 24 + rand() * 14);

  return {
    base: first.base,
    pools: [
      { ...p1, r: 58, color: first.primary, opacity: 0.95 },
      { ...p2, r: 54, color: second.primary, opacity: 0.9 },
      { ...p3, r: 40, color: second.secondary, opacity: 0.65 },
    ],
    ink: first.ink,
  };
}
