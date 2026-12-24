import { Injectable, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { ApiService } from './api.service';

/** What the site is called while no name is set, and until the server says. */
export const defaultSiteName = 'Kapwa';

/**
 * The site's name, which an admin sets on the System page: the sidebar and the start page show it, and the browser tab after
 * the page's name.
 * The app asks for it once, before it first draws.
 */
@Injectable({ providedIn: 'root' })
export class Site {
  private readonly api = inject(ApiService);

  readonly name = signal(defaultSiteName);

  /** Reads the name from the server. A failure keeps the name there is, so the app still starts. */
  async load(): Promise<void> {
    try {
      this.name.set((await firstValueFrom(this.api.site())).siteName);
    } catch {
      // The pages say what failed when they load; the name alone is no reason to stop.
    }
  }
}
