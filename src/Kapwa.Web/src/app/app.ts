import { Component, inject, signal } from '@angular/core';
import { NavigationEnd, Router, RouterLink, RouterOutlet } from '@angular/router';
import { HlmButton } from '@spartan-ng/helm/button';
import { SessionService } from './core/session.service';
import { SearchBox } from './search/search-box';

@Component({
  imports: [RouterOutlet, RouterLink, HlmButton, SearchBox],
  selector: 'app-root',
  templateUrl: './app.html',
})
export class App {
  protected readonly session = inject(SessionService);

  private readonly router = inject(Router);

  /** The tree the current page belongs to: the segment after `/trees/`, or null outside a tree. */
  protected readonly treeId = signal<string | null>(null);

  constructor() {
    this.readTreeId();
    this.router.events.subscribe((event) => {
      if (event instanceof NavigationEnd) {
        this.readTreeId();
      }
    });
  }

  private readTreeId(): void {
    const segments = this.router.parseUrl(this.router.url).root.children['primary']?.segments ?? [];
    this.treeId.set(segments.length >= 2 && segments[0].path === 'trees' ? segments[1].path : null);
  }

  protected signOut(): void {
    void this.session.signOut();
  }
}
