export interface Stretch {
  upright: boolean;
  /** The x of an upright stretch, the y of a level one. */
  at: number;
  from: number;
  to: number;
}

/** The straight stretches a link draws, and every point its path reaches. */
export function walk(path: string): { stretches: Stretch[]; points: { x: number; y: number }[] } {
  const stretches: Stretch[] = [];
  const points: { x: number; y: number }[] = [];
  let x = 0;
  let y = 0;
  for (const [, command, a, b] of path.matchAll(/([MHV])(-?[\d.]+)(?:,(-?[\d.]+))?/g)) {
    if (command === 'M') {
      [x, y] = [Number(a), Number(b)];
    } else if (command === 'H') {
      stretches.push({ upright: false, at: y, from: Math.min(x, Number(a)), to: Math.max(x, Number(a)) });
      x = Number(a);
    } else {
      stretches.push({ upright: true, at: x, from: Math.min(y, Number(a)), to: Math.max(y, Number(a)) });
      y = Number(a);
    }
    points.push({ x, y });
  }
  return { stretches, points };
}

