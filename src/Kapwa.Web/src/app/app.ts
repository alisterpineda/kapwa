import { Dialog } from '@angular/cdk/dialog';
import { Component, computed, inject, signal } from '@angular/core';
import { NavigationEnd, NavigationStart, Params, Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideBook, lucideChevronsUpDown, lucideFileText, lucideFolder, lucideHash, lucideLandmark, lucideLogOut, lucideMapPin, lucideSunMoon, lucideTreeDeciduous, lucideUsers } from '@ng-icons/lucide';
import { HlmBreadcrumbImports } from '@spartan-ng/helm/breadcrumb';
import { HlmDialogService } from '@spartan-ng/helm/dialog';
import { HlmDropdownMenuImports } from '@spartan-ng/helm/dropdown-menu';
import { HlmSidebarImports } from '@spartan-ng/helm/sidebar';
import { HlmSkeletonImports } from '@spartan-ng/helm/skeleton';
import { RecordIds } from './core/record-ids';
import { PageNames } from './core/page-names';
import { SessionService } from './core/session.service';
import { Trail } from './core/trail';
import { SearchBox } from './search/search-box';
import { dialogFits } from './edit/open-dialog';
import { ThemeDialog } from './shell/theme-dialog';

/** One step of the header's trail to the page that is open. */
interface Crumb {
  /** What the step is called, or null while the page has not said. */
  label: string | null;
  /** Where the step leads. The last step, the page that is open, leads nowhere. */
  link?: string;
}

/**
 * The frame around every page: for whoever is signed in, a sidebar that collapses to its icons, with the app's name,
 * one item for each kind of record, which leads to the list of them, and, in its footer, the user's menu, which chooses
 * the theme and signs out; and beside it the page under a header that says where the page is and searches. Nothing in
 * the frame adds a record: each list page has the button for its own kind. With nobody signed in there is no sidebar and
 * the header holds the app's name alone.
 */
@Component({
  imports: [
    RouterOutlet,
    RouterLink,
    RouterLinkActive,
    NgIcon,
    HlmBreadcrumbImports,
    HlmDropdownMenuImports,
    HlmSidebarImports,
    HlmSkeletonImports,
    SearchBox,
  ],
  providers: [provideIcons({ lucideBook, lucideChevronsUpDown, lucideFileText, lucideFolder, lucideHash, lucideLandmark, lucideLogOut, lucideMapPin, lucideSunMoon, lucideTreeDeciduous, lucideUsers })],
  selector: 'app-root',
  templateUrl: './app.html',
})
export class App {
  protected readonly session = inject(SessionService);
  protected readonly recordIds = inject(RecordIds);
  private readonly router = inject(Router);
  private readonly pageNames = inject(PageNames);
  private readonly dialogs = inject(HlmDialogService);
  /** Every open dialog, whichever service opened it. */
  private readonly openDialogs = inject(Dialog);

  /**
   * The route of the page that is open: its parameters, the first segment of its path, which names the sidebar item it is
   * under, and what it adds to the header's trail.
   */
  private readonly page = signal<{ params: Params; section: string | undefined; trail: Trail | null; wide: boolean }>({
    params: {},
    section: undefined,
    trail: null,
    wide: false,
  });

  /**
   * Whether the page is a workspace that uses the whole width beside the sidebar and sets its own margins, as a route
   * says with `data.wide`; other pages keep to a column of reading width.
   */
  protected readonly wide = computed(() => this.page().wide);

  /** The sidebar's items: each kind of record, with the page that lists it. */
  protected readonly kinds = [
    { path: '/persons', label: 'People', icon: 'lucideUsers' },
    { path: '/citations', label: 'Citations', icon: 'lucideFileText' },
    { path: '/places', label: 'Places', icon: 'lucideMapPin' },
    { path: '/sources', label: 'Sources', icon: 'lucideBook' },
    { path: '/repositories', label: 'Repositories', icon: 'lucideLandmark' },
    { path: '/files', label: 'Files', icon: 'lucideFolder' },
  ];

  protected readonly signOutFailed = signal(false);

  /**
   * The header's trail: the sidebar item the page is under, then the record the page shows, or the page's own name, then
   * the view of the record when the page is one. On a list page the trail is the sidebar item alone, and on a
   * page under no sidebar item, such as search, there is no trail.
   */
  protected readonly crumbs = computed<Crumb[]>(() => {
    const { params, section, trail } = this.page();
    const kind = this.kinds.find((k) => k.path === `/${section}`);
    if (!kind) {
      return [];
    }
    const root: Crumb = { label: kind.label, link: kind.path };
    if (trail && 'page' in trail) {
      return [root, { label: trail.page }];
    }
    const id: string | undefined = trail ? params[trail.record] : undefined;
    if (!trail || !id) {
      return [{ label: root.label }];
    }
    const record: Crumb = { label: this.pageNames.of(id), link: `${kind.path}/${id}` };
    return trail.view ? [root, record, { label: trail.view }] : [root, { label: record.label }];
  });

  constructor() {
    this.readPage();
    this.router.events.subscribe((event) => {
      // A dialog belongs to the page it was opened on, so a link followed from inside one does not leave it open. A
      // navigation that changes only the query or the fragment stays on the page, as the page's own do, and keeps it.
      if (event instanceof NavigationStart && pathOf(event.url) !== pathOf(this.router.url)) {
        this.openDialogs.closeAll();
      }
      if (event instanceof NavigationEnd) {
        this.readPage();
        this.signOutFailed.set(false);
      }
    });
  }

  private readPage(): void {
    let route = this.router.routerState.snapshot.root;
    while (route.firstChild) {
      route = route.firstChild;
    }
    this.page.set({
      params: route.params,
      section: route.pathFromRoot.flatMap((r) => r.url)[0]?.path,
      trail: (route.data['trail'] as Trail | undefined) ?? null,
      wide: route.data['wide'] === true,
    });
  }

  /**
   * Moves the keyboard to the page's content, past the sidebar and the header. Under the app's base href a bare
   * `#content` would load `/#content`, so the link's own navigation is stopped.
   */
  protected skipToContent(event: Event): void {
    event.preventDefault();
    document.getElementById('content')?.focus();
  }

  /** Opens the dialog that chooses the app's theme. */
  protected openTheme(): void {
    this.dialogs.open(ThemeDialog, { contentClass: `sm:max-w-sm ${dialogFits}` });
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

/** A URL without its query and fragment. */
function pathOf(url: string): string {
  return url.split(/[?#]/)[0];
}
