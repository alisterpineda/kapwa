import { Dialog } from '@angular/cdk/dialog';
import { Component, computed, effect, inject, linkedSignal, signal, untracked } from '@angular/core';
import { Title } from '@angular/platform-browser';
import { GuardsCheckEnd, NavigationEnd, Params, Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideBook, lucideChevronRight, lucideChevronsUpDown, lucideFileText, lucideFolder, lucideLandmark, lucideLogIn, lucideLogOut, lucideMapPin, lucideNotebookPen, lucideRefreshCw, lucideSearch, lucideSettings, lucideSunMoon, lucideTriangleAlert, lucideUserRound, lucideUsers } from '@ng-icons/lucide';
import { HlmAvatarImports } from '@spartan-ng/helm/avatar';
import { HlmBreadcrumbImports } from '@spartan-ng/helm/breadcrumb';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmCollapsibleImports } from '@spartan-ng/helm/collapsible';
import { HlmDialogService } from '@spartan-ng/helm/dialog';
import { HlmDropdownMenuImports } from '@spartan-ng/helm/dropdown-menu';
import { HlmKbdImports } from '@spartan-ng/helm/kbd';
import { HlmSeparator } from '@spartan-ng/helm/separator';
import { HlmSidebarImports } from '@spartan-ng/helm/sidebar';
import { HlmSkeletonImports } from '@spartan-ng/helm/skeleton';
import { HlmToasterImports } from '@spartan-ng/helm/sonner';
import { AppUpdate } from './core/app-update';
import { Keyboard } from './core/keyboard';
import { pathOf } from './core/leaving';
import { LiveHub } from './core/live-hub';
import { OpenIssueCounts } from './core/open-issue-counts';
import { openRoute } from './core/open-route';
import { PageNames } from './core/page-names';
import { readPreference, writePreference } from './core/preferences';
import { RecordKind, issuesPage, recordKinds } from './core/record-kinds';
import { roleLabels, SessionService } from './core/session.service';
import { Site } from './core/site';
import { AppTheme } from './core/theme';
import { Trail } from './core/trail';
import { joinKnown } from './persons/person-lines';
import { CommandPalette } from './search/command-palette';
import { ConfirmHost } from './edit/confirm-dialog';
import { OpenEdits } from './edit/dialog-changes';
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

/** The sidebar item a page is under. Admin has no page of its own, so it leads nowhere. */
interface Section {
  label: string;
  link?: string;
}

/** Where the browser keeps whether the sidebar's Admin item is open. */
const adminOpenKey = 'kapwa.sidebar.admin';

/**
 * The frame around every page: for whoever may read the tree, a sidebar that collapses to its icons, with the site's
 * name, one item for each kind of record, in groups, which leads to the list of them, the number of open issues beside
 * Issues, for an admin an item that opens to the admin's pages, and, in its footer, the user's menu, which leads to
 * the user's preferences, chooses the theme and signs out, or for someone with no session a link to sign in; and
 * beside it the page under a header that says where the page is and opens the command palette, which ⌘K or Ctrl+K opens
 * too. For someone with no session the header has a Sign in button as well, since on a phone the sidebar, and the link in
 * it, starts closed. The palette's actions add a person or a citation; otherwise each list page has the button for its own kind.
 * For someone who may not read the tree, signed out or waiting for an admin to give them a role, there is no sidebar,
 * the header holds the site's name alone, and the keys open nothing. While a newer build of the app is being served,
 * a "Reload to update" button heads the sidebar's footer.
 */
@Component({
  imports: [
    RouterOutlet,
    RouterLink,
    RouterLinkActive,
    NgIcon,
    HlmAvatarImports,
    HlmBreadcrumbImports,
    HlmCollapsibleImports,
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
  providers: [provideIcons({ lucideBook, lucideChevronRight, lucideChevronsUpDown, lucideFileText, lucideFolder, lucideLandmark, lucideLogIn, lucideLogOut, lucideMapPin, lucideNotebookPen, lucideRefreshCw, lucideSearch, lucideSettings, lucideSunMoon, lucideTriangleAlert, lucideUserRound, lucideUsers })],
  selector: 'app-root',
  host: {
    '(window:beforeunload)': 'onBeforeUnload($event)',
    '(window:focus)': 'session.forget()',
    '(document:visibilitychange)': 'session.forget()',
  },
  templateUrl: './app.html',
})
export class App {
  protected readonly session = inject(SessionService);
  /** Whether a newer build of the app is being served, which the sidebar's footer says. */
  protected readonly appUpdate = inject(AppUpdate);
  /** The site's name, which the sidebar, the bare header and the browser tab show. */
  protected readonly site = inject(Site);
  /** The theme shown, which the toaster follows. */
  protected readonly theme = inject(AppTheme);
  private readonly router = inject(Router);
  private readonly issueCounts = inject(OpenIssueCounts);
  private readonly pageNames = inject(PageNames);
  private readonly title = inject(Title);
  private readonly dialogs = inject(HlmDialogService);
  private readonly hub = inject(LiveHub);
  /** Every open dialog, whichever service opened it. */
  private readonly openDialogs = inject(Dialog);
  private readonly openEdits = inject(OpenEdits);

  /** What the account menu calls whoever is signed in: their user name, or their role when a shared password opened the session. */
  protected readonly accountName = computed(() => {
    const user = this.session.user();
    return user ? (user.userName ?? roleLabels[user.role]) : '';
  });

  /** The keys that open the command palette, as the header's search button shows them. */
  protected readonly paletteShortcut = inject(Keyboard).shortcut('K');

  /**
   * The route of the page that is open: its parameters, the first segment of its path, which names the sidebar item it is
   * under, and what it adds to the header's trail. `opened` is false until the first page has opened.
   */
  private readonly page = signal<{ opened: boolean; params: Params; section: string | undefined; trail: Trail | null; wide: boolean }>({
    opened: false,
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
   * Whether the header has the Sign in button: for someone with no session, except on the sign-in page itself. Until the
   * first page has opened, the button would not know which page that is, nor which one to come back to.
   */
  protected readonly offersSignIn = computed(() => {
    const { opened, section } = this.page();
    return opened && section !== 'sign-in' && this.session.user() === null;
  });

  /**
   * The sidebar's items, in groups: each kind of record, with the page that lists it. The people and places of the tree
   * and the memos about them come first, under no label, then the evidence, from the citation down to where it is kept.
   * Last, for whoever reads everything, is the upkeep of the tree: its issues, which the template follows with the Admin item. A
   * kind the reader is given none of is left out.
   */
  protected readonly groups = computed<{ label: string | null; items: { path: string; label: string; icon: string }[] }[]>(() => [
    { label: null, items: this.kindsRead('persons', 'places', 'memos') },
    { label: 'Evidence', items: this.kindsRead('citations', 'sources', 'repositories', 'files') },
    ...(this.session.readsAll() ? [{ label: null, items: [issuesPage] }] : []),
  ]);

  private kindsRead(...kinds: RecordKind[]) {
    return kinds.filter((kind) => this.session.readsKind(kind)).map((kind) => recordKinds[kind]);
  }

  protected readonly issuesPath = issuesPage.path;

  /** How many issues are open, which the sidebar says beside Issues. */
  protected readonly openIssues = computed(() => this.issueCounts.counts()?.open ?? 0);

  /** The admin's pages, under the sidebar's Admin item, which only an admin sees. */
  protected readonly adminPages = [
    { path: '/admin/users', label: 'Users' },
    { path: '/admin/access', label: 'Access' },
    { path: '/admin/system', label: 'System' },
  ];

  /** Whether the admin last left the Admin item open, which it is not until they open it. */
  private readonly adminLeftOpen = signal(readPreference(adminOpenKey) === 'open');

  private readonly onAdminPage = computed(() => this.page().section === 'admin');

  /**
   * Whether the Admin item is open: as the admin left it, except that coming to one of its pages opens it, so that the
   * sidebar shows where the page is.
   */
  protected readonly adminOpen = linkedSignal({
    source: this.onAdminPage,
    computation: (onAdminPage) => onAdminPage || untracked(this.adminLeftOpen),
  });

  /**
   * Where the open page is, which the header's trail and the browser tab both say: the sidebar item it is under, or null
   * on a page under none, such as search; then the page's own name, or the record it shows and which view of it. A list
   * page has neither.
   */
  private readonly place = computed<{ section: Section | null; page: string | null; record: { id: string; view: string | null } | null }>(() => {
    const { params, section, trail } = this.page();
    // A page the sidebar leaves out still says where it is, for whoever opens its address.
    const kind = [...Object.values(recordKinds), issuesPage].find((k) => k.path === `/${section}`);
    const id: string | undefined = trail && 'record' in trail ? params[trail.record] : undefined;
    return {
      section: section === 'admin' ? { label: 'Admin' } : kind ? { label: kind.label, link: kind.path } : null,
      page: trail && 'page' in trail ? trail.page : null,
      record: trail && 'record' in trail && id ? { id, view: trail.view ?? null } : null,
    };
  });

  /**
   * The header's trail: the sidebar item the page is under, then the record the page shows, or the page's own name, then
   * the view of the record when the page is one. On a list page the trail is the sidebar item alone, and on a
   * page under no sidebar item, such as search, there is no trail.
   */
  protected readonly crumbs = computed<Crumb[]>(() => {
    const { section, page, record } = this.place();
    if (!section) {
      return [];
    }
    if (page !== null) {
      return [section, { label: page }];
    }
    if (!record) {
      return [{ label: section.label }];
    }
    const name = this.pageNames.of(record.id);
    return record.view
      ? [section, { label: name, link: `${section.link}/${record.id}` }, { label: record.view }]
      : [section, { label: name }];
  });

  /**
   * The browser tab's title: the page that is open, then the site's name, since a narrow tab cuts off the end. A record's
   * page goes by the record's name, with the view after it when the page is one, and by its sidebar item until the page
   * has said the name. The start page, and a page that says nothing of itself, goes by the site's name alone.
   */
  private readonly tabTitle = computed(() => {
    const { section, page, record } = this.place();
    const name = record && this.pageNames.tabOf(record.id);
    const shown = page ?? (name ? joinKnown([name, record.view], ', ') : (section?.label ?? null));
    return joinKnown([shown, this.site.name()]);
  });

  constructor() {
    this.readPage();
    effect(() => this.title.setTitle(this.tabTitle()));
    // The hub takes only whoever may read the tree, so its connection is open for as long as they may. It decides what to
    // tell a connection when that opens, by whether the user reads everything, so a change of either opens another.
    effect(() => {
      const canRead = this.session.canRead();
      this.session.readsAll();
      void this.hub.stop();
      if (canRead) {
        this.hub.start();
      }
    });
    this.router.events.subscribe((event) => {
      // A dialog belongs to the page it was opened on, so going to another page closes it, once the guards, which ask
      // about what was typed in one, have let that page open. A navigation that changes only the query or the fragment
      // stays on the page, as the page's own do, and keeps it.
      if (event instanceof GuardsCheckEnd && event.shouldActivate && pathOf(event.urlAfterRedirects) !== pathOf(this.router.url)) {
        this.openDialogs.closeAll();
      }
      if (event instanceof NavigationEnd) {
        this.readPage();
      }
    });
  }

  private readPage(): void {
    const route = openRoute(this.router.routerState.snapshot);
    this.page.set({
      opened: this.router.navigated,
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

  /** Opens or closes the Admin item, and keeps it so for the next visit. */
  protected setAdminOpen(open: boolean): void {
    this.adminOpen.set(open);
    this.adminLeftOpen.set(open);
    writePreference(adminOpenKey, open ? 'open' : 'closed');
  }

  /** Has the browser ask before a reload or a closed tab loses what an open edit dialog holds, or a save it is sending. */
  protected onBeforeUnload(event: BeforeUnloadEvent): void {
    if (this.openEdits.changed() || this.openEdits.saving()) {
      event.preventDefault();
    }
  }

  /**
   * The page a Sign in link brings someone with no session back to: the one that is open or, on the sign-in page, the
   * one that page already leads to.
   */
  protected signInReturnUrl(): string {
    const url = this.router.url;
    return pathOf(url) === '/sign-in' ? (this.router.parseUrl(url).queryParamMap.get('returnUrl') ?? '/') : url;
  }

  /** Goes to the page of the user's own preferences. */
  protected openPreferences(): void {
    void this.router.navigateByUrl('/preferences');
  }

  /** Opens the dialog that chooses the app's theme. */
  protected openTheme(): void {
    this.dialogs.open(ThemeDialog, { contentClass: `sm:max-w-sm ${dialogFits}` });
  }

  protected signOut(): Promise<void> {
    return this.session.signOut();
  }
}
