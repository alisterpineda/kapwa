import { Injectable, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { ApiService } from './api.service';
import { MapsView } from './models';

/** What the site is called while no name is set, and until the server says. */
export const defaultSiteName = 'Kapwa';

/** Pages show no maps, until the server says otherwise. */
export const mapsOff: MapsView = { enabled: false, lightStyleUrl: null, darkStyleUrl: null };

/**
 * What an admin sets on the System page for the whole site: its name, which the sidebar and the start page show, and the
 * browser tab after the page's name, and whether pages show maps and how those are drawn.
 * The app asks for both once, before it first draws.
 */
@Injectable({ providedIn: 'root' })
export class Site {
  private readonly api = inject(ApiService);

  readonly name = signal(defaultSiteName);
  readonly maps = signal(mapsOff);

  /** Reads both from the server. A failure keeps what there is, so the app still starts. */
  async load(): Promise<void> {
    try {
      const { siteName, maps } = await firstValueFrom(this.api.site());
      this.name.set(siteName);
      this.maps.set(maps);
    } catch {
      // The pages say what failed when they load; these alone are no reason to stop.
    }
  }
}
