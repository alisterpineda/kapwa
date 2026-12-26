import { Injectable } from '@angular/core';

/** The browser's address, behind a seam so specs can stand in for it. */
@Injectable({ providedIn: 'root' })
export class BrowserLocation {
  href(): string {
    return window.location.href;
  }

  /** Leaves for `url` with a full page load. */
  assign(url: string): void {
    window.location.assign(url);
  }

  /** Loads the page again. */
  reload(): void {
    window.location.reload();
  }
}
