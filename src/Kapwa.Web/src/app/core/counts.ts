/** "1 fact" or "3 facts": the count with its noun, singular when 1. */
export function countText(count: number, singular: string, plural = `${singular}s`): string {
  return `${count} ${count === 1 ? singular : plural}`;
}
