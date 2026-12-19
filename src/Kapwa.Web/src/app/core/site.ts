import { Injectable, effect, inject, signal } from '@angular/core';
import { Title } from '@angular/platform-browser';
import { firstValueFrom } from 'rxjs';
import { ApiService } from './api.service';

/** What the site is called while no name is set, and until the server says. */
export const defaultSiteName = 'Kapwa';

/**
 * The site's name, which an admin sets on the System page: the sidebar, the start page and the browser tab show it.
 * The app asks for it once, before it first draws.
 */
@Injectable({ providedIn: 'root' })
export class Site {
  private readonly api = inject(ApiService);
  private readonly title = inject(Title);

  readonly name = signal(defaultSiteName);

  constructor() {
    effect(() => this.title.setTitle(this.name()));
  }

  /** Reads the name from the server. A failure keeps the name there is, so the app still starts. */
  async load(): Promise<void> {
    try {
      this.name.set((await firstValueFrom(this.api.site())).siteName);
    } catch {
      // The pages say what failed when they load; the name alone is no reason to stop.
    }
  }
}
