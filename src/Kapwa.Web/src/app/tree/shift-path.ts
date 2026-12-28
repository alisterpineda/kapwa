/** Moves every absolute coordinate in path data made of M, H and V commands, as the lines of the charts are. */
export function shiftPath(path: string, dx: number, dy: number): string {
  return path.replace(/([MHV])(-?[\d.]+)(?:,(-?[\d.]+))?/g, (_, command: string, a: string, b?: string) => {
    if (command === 'M') {
      return `M${Number(a) + dx},${Number(b) + dy}`;
    }
    return command === 'H' ? `H${Number(a) + dx}` : `V${Number(a) + dy}`;
  });
}
