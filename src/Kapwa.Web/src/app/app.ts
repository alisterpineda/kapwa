import { Dialog } from '@angular/cdk/dialog';
import { Component, computed, effect, inject, isDevMode, signal } from '@angular/core';
import { NavigationEnd, NavigationStart, Params, Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideBook, lucideChevronsUpDown, lucideFileText, lucideFolder, lucideLandmark, lucideLogIn, lucideLogOut, lucideMapPin, lucideNotebookPen, lucideRefreshCw, lucideSearch, lucideGlobe, lucideSettings, lucideSunMoon, lucideTriangleAlert, lucideUserCog, lucideUsers } from '@ng-icons/lucide';
import { HlmAvatarImports } from '@spartan-ng/helm/avatar';
import { HlmBreadcrumbImports } from '@spartan-ng/helm/breadcrumb';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmDialogService } from '@spartan-ng/helm/dialog';
import { HlmDropdownMenuImports } from '@spartan-ng/helm/dropdown-menu';
import { HlmKbdImports } from '@spartan-ng/helm/kbd';
import { HlmSeparator } from '@spartan-ng/helm/separator';
import { HlmSidebarImports } from '@spartan-ng/helm/sidebar';
import { HlmSkeletonImports } from '@spartan-ng/helm/skeleton';
import { HlmToasterImports } from '@spartan-ng/helm/sonner';
import { AppUpdate } from './core/app-update';
import { BrowserLocation } from './core/browser-location';
import { Keyboard } from './core/keyboard';
import { LiveHub } from './core/live-hub';
import { OpenIssueCounts } from './core/open-issue-counts';
import { PageNames } from './core/page-names';
import { issuesPage, recordKinds } from './core/record-kinds';
import { returnTarget, signInUrl } from './core/session.guard';
import { SessionService } from './core/session.service';
import { Site } from './core/site';
import { AppTheme } from './core/theme';
import { Trail } from './core/trail';
import { CommandPalette } from './search/command-palette';
import { ConfirmHost } from './edit/confirm-dialog';
import { dialogFits } from './edit/open-dialog';
import { Logo } from './shell/logo';
import { ThemeDialog } from './shell/theme-dialog';

/** One step of the header's trail to the page that is open. */
interface Crumb {
  /** What the step is called, or null while the page has not said. */
  label: string | null;
  /** Where the step leads. The last step, the page that is open, leads nowhere. */
  link?: string;
}

/**
 * The frame around every page: for whoever may read the tree, a sidebar that collapses to its icons, with the site's
 * name, one item for each kind of record, which leads to the list of them, the number of open issues beside Issues, and,
 * in its footer, the user's menu, which chooses the theme and signs out, or for a visitor with no session a link to
 * sign in; and beside it the page under a
 * header that says where the page is and opens the command palette, which ⌘K or Ctrl+K opens too. The palette's actions
 * add a person or a citation; otherwise each list page has the button for its own kind. For someone who may not read
 * the tree, signed out or waiting for an admin to give them a role, there is no sidebar, the header holds the site's
 * name alone, and the keys open nothing. While a newer build of the app is being served, a
 * "Reload to update" button heads the sidebar's footer.
 */
@Component({
  imports: [
    RouterOutlet,
    RouterLink,
    RouterLinkActive,
    NgIcon,
    HlmAvatarImports,
    HlmBreadcrumbImports,
    HlmDropdownMenuImports,
    HlmKbdImports,
    HlmSeparator,
    HlmSidebarImports,
    HlmSkeletonImports,
    HlmButton,
    HlmToasterImports,
    CommandPalette,
    ConfirmHost,
    Logo,
  ],
  providers: [provideIcons({ lucideBook, lucideChevronsUpDown, lucideFileText, lucideFolder, lucideLandmark, lucideLogIn, lucideLogOut, lucideMapPin, lucideNotebookPen, lucideRefreshCw, lucideSearch, lucideGlobe, lucideSettings, lucideSunMoon, lucideTriangleAlert, lucideUserCog, lucideUsers })],
  selector: 'app-root',
  templateUrl: './app.html',
})
export class App {
  protected readonly session = inject(SessionService);
  /** Whether a newer build of the app is being served, which the sidebar's footer says. */
  protected readonly appUpdate = inject(AppUpdate);
  /** The site's name, which the sidebar and the bare header show. */
  protected readonly site = inject(Site);
  /** The theme shown, which the toaster follows. */
  protected readonly theme = inject(AppTheme);
  private readonly router = inject(Router);
  private readonly issueCounts = inject(OpenIssueCounts);
  private readonly pageNames = inject(PageNames);
  private readonly dialogs = inject(HlmDialogService);
  private readonly location = inject(BrowserLocation);
  private readonly hub = inject(LiveHub);
  /** Every open dialog, whichever service opened it. */
  private readonly openDialogs = inject(Dialog);
  /** The keys that open the command palette, as the header's search button shows them. */
  protected readonly paletteShortcut = inject(Keyboard).shortcut('K');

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

  /**
   * The sidebar's items: each kind of record, with the page that lists it. The tree comes first, then the evidence, from
   * the citation down to where it is kept, with the research notes on it after the citations. Whoever may edit has the
   * issues to work through after the research notes.
   */
  protected readonly items = computed<{ path: string; label: string; icon: string }[]>(() => [
    ...(['persons', 'places', 'citations', 'researchNotes'] as const).map((kind) => recordKinds[kind]),
    ...(this.session.canEdit() ? [issuesPage] : []),
    ...(['sources', 'repositories', 'files'] as const).map((kind) => recordKinds[kind]),
  ]);

  protected readonly issuesPath = issuesPage.path;

  /** How many issues are open, which the sidebar says beside Issues. */
  protected readonly openIssues = computed(() => this.issueCounts.counts()?.open ?? 0);

  /** The admin's pages, in the sidebar's Admin group, which only an admin sees. */
  protected readonly adminPages = [
    { path: '/admin/users', label: 'Users', icon: 'lucideUserCog' },
    { path: '/admin/access', label: 'Access', icon: 'lucideGlobe' },
    { path: '/admin/system', label: 'System', icon: 'lucideSettings' },
  ];

  /**
   * The header's trail: the sidebar item the page is under, then the record the page shows, or the page's own name, then
   * the view of the record when the page is one. On a list page the trail is the sidebar item alone, and on a
   * page under no sidebar item, such as search, there is no trail.
   */
  protected readonly crumbs = computed<Crumb[]>(() => {
    const { params, section, trail } = this.page();
    if (section === 'admin') {
      return [{ label: 'Admin' }, ...(trail && 'page' in trail ? [{ label: trail.page }] : [])];
    }
    const kind = this.items().find((k) => k.path === `/${section}`);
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
    // The hub takes only whoever may read the tree, so its connection is open for as long as they may. It decides what to
    // tell a connection when that opens, by whether the user may edit, so a change of either opens another.
    effect(() => {
      const canRead = this.session.canRead();
      this.session.canEdit();
      void this.hub.stop();
      if (canRead) {
        this.hub.start();
      }
    });
    this.router.events.subscribe((event) => {
      // A dialog belongs to the page it was opened on, so a link followed from inside one does not leave it open. A
      // navigation that changes only the query or the fragment stays on the page, as the page's own do, and keeps it.
      if (event instanceof NavigationStart && pathOf(event.url) !== pathOf(this.router.url)) {
        this.openDialogs.closeAll();
      }
      if (event instanceof NavigationEnd) {
        this.readPage();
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

  /** The address that signs a visitor in and brings them back to the page that is open. */
  protected signInHref(): string {
    return signInUrl(returnTarget(this.location, isDevMode()));
  }

  /** Opens the dialog that chooses the app's theme. */
  protected openTheme(): void {
    this.dialogs.open(ThemeDialog, { contentClass: `sm:max-w-sm ${dialogFits}` });
  }

  protected signOut(): Promise<void> {
    return this.session.signOut();
  }
}

/** A URL without its query and fragment. */
function pathOf(url: string): string {
  return url.split(/[?#]/)[0];
}
