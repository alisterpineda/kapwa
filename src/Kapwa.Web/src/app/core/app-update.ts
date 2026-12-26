import { HttpClient } from '@angular/common/http';
import { DOCUMENT, DestroyRef, Injectable, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { BrowserLocation } from './browser-location';
import { LiveHub } from './live-hub';

/** What the user is told when a newer build stands in the way of what they asked for. */
export const updatedMessage = 'Kapwa has been updated. Reload to get the latest version.';

const assetSelector = 'script[src], link[rel="stylesheet"][href]';

/**
 * Finds out that a newer build of the web app is being served. The built files carry a hash in their names, so a newer
 * build's page names a script or a stylesheet that the running page does not have. The page is requested when the live
 * hub reconnects, as it does after an upgrade restarts the API, and when the tab becomes visible again; `OpenFailures`
 * asks for it when a page or a dialog cannot be opened, and the page for an unknown address when it opens. Once an update
 * is available no further request is made. The hub is only listened to, never opened.
 */
@Injectable({ providedIn: 'root' })
export class AppUpdate {
  private readonly destroyRef = inject(DestroyRef);
  private readonly document = inject(DOCUMENT);
  private readonly http = inject(HttpClient);
  private readonly hub = inject(LiveHub);
  private readonly location = inject(BrowserLocation);
  /** The running build's files, read before the dev server swaps a stylesheet's address for one of its own. */
  private readonly running = new Set(assetsOf(this.document));
  private readonly isAvailable = signal(false);

  /** Whether a newer build than the running one is being served. */
  readonly available = this.isAvailable.asReadonly();

  /** Starts checking when the hub reconnects and when the tab is shown again. */
  start(): void {
    const reconnected = this.hub.reconnected.subscribe(() => void this.check());
    const checkIfShown = () => {
      if (this.document.visibilityState === 'visible') {
        void this.check();
      }
    };
    this.document.addEventListener('visibilitychange', checkIfShown);
    this.destroyRef.onDestroy(() => {
      reconnected.unsubscribe();
      this.document.removeEventListener('visibilitychange', checkIfShown);
    });
  }

  /** Requests the served page and answers once it is compared with the running one; a failed request finds nothing. */
  async check(): Promise<void> {
    if (this.isAvailable()) {
      return;
    }
    let text: string;
    try {
      // Not /index.html, which the API serves as a plain file: only the app's own addresses are sent with no-cache.
      text = await firstValueFrom(this.http.get('/', { responseType: 'text' }));
    } catch {
      return;
    }
    const served = new DOMParser().parseFromString(text, 'text/html');
    if (assetsOf(served).some((name) => !this.running.has(name))) {
      this.isAvailable.set(true);
    }
  }

  /** Reloads the page, which loads the newer build. */
  reload(): void {
    this.location.reload();
  }
}

/** The addresses of a page's scripts and stylesheets, as written in the page. */
function assetsOf(page: Document): string[] {
  return Array.from(page.querySelectorAll(assetSelector), (element) =>
    element.getAttribute(element.localName === 'script' ? 'src' : 'href'),
  ).filter((name): name is string => name !== null);
}
