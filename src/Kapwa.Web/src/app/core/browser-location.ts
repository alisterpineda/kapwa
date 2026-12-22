import { Injectable } from '@angular/core';

/** The browser's address, behind a seam so specs can stand in for it. */
@Injectable({ providedIn: 'root' })
export class BrowserLocation {
  href(): string {
    return window.location.href;
  }

  /** Path, query and fragment: the page without its origin. */
  path(): string {
    const { pathname, search, hash } = window.location;
    return pathname + search + hash;
  }

  assign(url: string): void {
    window.location.assign(url);
  }

  /** Loads the page again. */
  reload(): void {
    window.location.reload();
  }
}
