import { ElementRef, Injector, afterNextRender } from '@angular/core';

/**
 * Once the page has rendered, scrolls the first match under the host into view, no further than needed, and hands it on.
 * jsdom has no `scrollIntoView`, hence the guard.
 */
export function scrollToDrawn(host: ElementRef<HTMLElement>, injector: Injector, selector: string, then?: (drawn: HTMLElement) => void): void {
  afterNextRender(
    () => {
      const drawn = host.nativeElement.querySelector<HTMLElement>(selector);
      if (drawn) {
        drawn.scrollIntoView?.({ block: 'nearest' });
        then?.(drawn);
      }
    },
    { injector },
  );
}

/** Once the page has rendered, scrolls the first new line under the host into view and puts the cursor in its first field. */
export function focusNewLine(host: ElementRef<HTMLElement>, injector: Injector, lineSelector: string, fieldSelector: string): void {
  scrollToDrawn(host, injector, lineSelector, (line) => line.querySelector<HTMLElement>(fieldSelector)?.focus());
}
