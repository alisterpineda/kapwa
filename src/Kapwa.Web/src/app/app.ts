import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { NavigationEnd, Params, Router, RouterLink, RouterOutlet } from '@angular/router';
import { NgIcon, provideIcons } from '@ng-icons/core';
import {
  lucideChevronsUpDown,
  lucideLogOut,
  lucideNetwork,
  lucideSunMoon,
  lucideTreeDeciduous,
} from '@ng-icons/lucide';
import { HlmBreadcrumbImports } from '@spartan-ng/helm/breadcrumb';
import { HlmDialogService } from '@spartan-ng/helm/dialog';
import { HlmDropdownMenuImports } from '@spartan-ng/helm/dropdown-menu';
import { HlmSidebarImports } from '@spartan-ng/helm/sidebar';
import { HlmSkeletonImports } from '@spartan-ng/helm/skeleton';
import { ApiService, TreeSummary } from './core/api.service';
import { PageNames } from './core/page-names';
import { SessionService } from './core/session.service';
import { Trail } from './core/trail';
import { SearchBox } from './search/search-box';
import { ThemeDialog } from './shell/theme-dialog';

/** What the header's trail calls a tree whose name is not known. */
const unknownTreeName = 'Tree';

/** One step of the header's trail to the page that is open. */
interface Crumb {
  /** What the step is called, or null while the page has not said. */
  label: string | null;
  /** Where the step leads. The last step, the page that is open, leads nowhere. */
  link?: string;
}

/**
 * The frame around every page: for whoever is signed in, a sidebar that collapses to its icons, with the app's name,
 * the user's trees and, in its footer, the user's menu, which chooses the theme and signs out; and beside it the page
 * under a header that says where the page is and searches the tree that is open. With nobody signed in there is no
 * sidebar and the header holds the app's name alone.
 */
@Component({
  imports: [
    RouterOutlet,
    RouterLink,
    NgIcon,
    HlmBreadcrumbImports,
    HlmDropdownMenuImports,
    HlmSidebarImports,
    HlmSkeletonImports,
    SearchBox,
  ],
  providers: [
    provideIcons({ lucideChevronsUpDown, lucideLogOut, lucideNetwork, lucideSunMoon, lucideTreeDeciduous }),
  ],
  selector: 'app-root',
  templateUrl: './app.html',
})
export class App {
  protected readonly session = inject(SessionService);
  private readonly router = inject(Router);
  private readonly api = inject(ApiService);
  private readonly pageNames = inject(PageNames);
  private readonly dialogs = inject(HlmDialogService);

  /** The route of the page that is open: its parameters, and what it adds to the header's trail. */
  private readonly page = signal<{ params: Params; trail: Trail | null }>({ params: {}, trail: null });

  /** The signed-in user's trees, for the sidebar and for naming the tree that is open; null until they have loaded. */
  protected readonly trees = signal<TreeSummary[] | null>(null);
  /** Whether the trees could not be loaded, so the sidebar does not say there are none. */
  protected readonly treesFailed = signal(false);
  protected readonly signOutFailed = signal(false);

  /** Who is signed in, by ID: it changes only when the user does, not each time the session is checked. */
  private readonly userId = computed(() => this.session.user()?.userId ?? null);

  /** The tree the current page belongs to, or null outside a tree. */
  protected readonly treeId = computed<string | null>(() => this.page().params['treeId'] ?? null);

  /** The header's trail: the tree, then the person or entry the page shows, then the view of it when the page is one. */
  protected readonly crumbs = computed<Crumb[]>(() => {
    const { params, trail } = this.page();
    const treeId = this.treeId();
    if (treeId === null) {
      return [{ label: 'Trees' }];
    }
    const treeLink = `/trees/${treeId}`;
    const tree: Crumb = { label: this.treeName(treeId), link: treeLink };
    const id: string | undefined = trail ? params[trail.record.param] : undefined;
    if (!trail || !id) {
      return [{ label: tree.label }];
    }
    const record: Crumb = { label: this.pageNames.of(id), link: `${treeLink}/${trail.record.path}/${id}` };
    return trail.view ? [tree, record, { label: trail.view }] : [tree, { label: record.label }];
  });

  constructor() {
    this.readPage();
    this.router.events.subscribe((event) => {
      if (event instanceof NavigationEnd) {
        this.readPage();
        this.signOutFailed.set(false);
      }
    });
    // The trees are asked for once for whoever is signed in, and forgotten when they sign out.
    effect((onCleanup) => {
      const userId = this.userId();
      untracked(() => {
        this.trees.set(null);
        this.treesFailed.set(false);
        if (userId === null) {
          return;
        }
        const request = this.api.trees().subscribe({
          next: (list) => this.trees.set(list),
          error: () => this.treesFailed.set(true),
        });
        onCleanup(() => request.unsubscribe());
      });
    });
  }

  /** What the tree is called: null while the trees are loading, and "Tree" when it is not among them or they failed. */
  private treeName(treeId: string): string | null {
    const trees = this.trees();
    if (trees === null) {
      return this.treesFailed() ? unknownTreeName : null;
    }
    return trees.find((tree) => tree.id === treeId)?.name ?? unknownTreeName;
  }

  private readPage(): void {
    let route = this.router.routerState.snapshot.root;
    while (route.firstChild) {
      route = route.firstChild;
    }
    this.page.set({ params: route.params, trail: (route.data['trail'] as Trail | undefined) ?? null });
  }

  /** Opens the dialog that chooses the app's theme. */
  protected openTheme(): void {
    this.dialogs.open(ThemeDialog, { contentClass: 'sm:max-w-sm' });
  }

  protected async signOut(): Promise<void> {
    this.signOutFailed.set(false);
    try {
      await this.session.signOut();
    } catch {
      // The session is still good, so the user stays where they are.
      this.signOutFailed.set(true);
    }
  }
}
