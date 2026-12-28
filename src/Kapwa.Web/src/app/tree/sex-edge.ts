const sexEdges: Record<string, string> = {
  male: 'border-l-sky-600/50 dark:border-l-sky-400/60',
  female: 'border-l-rose-600/50 dark:border-l-rose-400/60',
};

/** The colour of the thick left edge of a person's box, by their sex. */
export function sexEdge(sex: string | null | undefined): string {
  return sexEdges[sex ?? ''] ?? 'border-l-muted-foreground/50';
}
