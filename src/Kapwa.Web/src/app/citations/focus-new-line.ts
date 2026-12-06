import { ElementRef, Injector, afterNextRender } from '@angular/core';

/**
 * Once the page has rendered, scrolls the first new line under the host into view and puts the cursor in its first field.
 * jsdom has no `scrollIntoView`, hence the guard.
 */
export function focusNewLine(host: ElementRef<HTMLElement>, injector: Injector, lineSelector: string, fieldSelector: string): void {
  afterNextRender(
    () => {
      const line = host.nativeElement.querySelector<HTMLElement>(lineSelector);
      line?.scrollIntoView?.({ block: 'nearest' });
      line?.querySelector<HTMLElement>(fieldSelector)?.focus();
    },
    { injector },
  );
}
