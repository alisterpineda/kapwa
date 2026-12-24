/**
 * The look of a segmented control, a toggle group that sets a value or filters a list, copied from Spartan's tabs: the
 * selected option raised on a muted track. Bind both with `[class]` on a group of size `sm` with no variant and a spacing
 * above 0, at which Spartan leaves each item its own corners.
 */
export const segmentedTrack = 'h-8 rounded-lg data-[size=sm]:rounded-lg bg-muted p-[3px]';

/**
 * One option of a segmented control. Spartan paints the selected one both by `data-state` and by `aria-pressed`, so the
 * selected background is written for each.
 */
export const segmentedItem =
  'h-full rounded-md border border-transparent px-1.5 text-foreground/60 hover:bg-transparent hover:text-foreground dark:text-muted-foreground dark:hover:text-foreground data-[state=on]:bg-background data-[state=on]:text-foreground data-[state=on]:shadow-sm aria-pressed:bg-background dark:data-[state=on]:bg-input/30 dark:data-[state=on]:border-input dark:data-[state=on]:text-foreground dark:aria-pressed:bg-input/30';
