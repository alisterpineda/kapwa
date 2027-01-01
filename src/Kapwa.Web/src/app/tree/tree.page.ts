import { Component, ElementRef, Injector, afterNextRender, computed, effect, inject, signal, untracked, viewChild } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router } from '@angular/router';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideLocateFixed, lucideMaximize, lucideMinus, lucidePlus, lucideRotateCcw, lucideUserPlus } from '@ng-icons/lucide';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmButtonGroupImports } from '@spartan-ng/helm/button-group';
import { HlmDialogService } from '@spartan-ng/helm/dialog';
import { HlmSidebarService } from '@spartan-ng/helm/sidebar';
import { HlmTooltip } from '@spartan-ng/helm/tooltip';
import { Subject, filter, forkJoin, tap, merge } from 'rxjs';
import { ApiService } from '../core/api.service';
import { countText } from '../core/counts';
import { joinedList, unnamedPersonName } from '../core/labels';
import { LoadFailed } from '../core/load-failed';
import { MissingRecord } from '../core/missing-record';
import { SessionService } from '../core/session.service';
import { loadByRoute, namePageWhenLoaded, readyValue } from '../core/route-load';
import { openEditDialog } from '../edit/open-dialog';
import { relatedName } from '../persons/person-lines';
import { RelativeDialog } from '../persons/relative-dialog';
import { PanZoom, PanZoomContent, Point } from './pan-zoom';
import { TreeBox } from './tree-box';
import {
  Direction,
  TreeCharts,
  ancestorStep,
  ancestorsToRead,
  descendantStep,
  descendantsToRead,
  firstOpenDown,
  firstOpenUp,
  formatIds,
  graftAncestors,
  graftDescendants,
  parseIds,
  rootAncestorGenerations,
  rootDescendantGenerations,
  treeSiblingRows,
  siblingsToRead,
} from './tree-data';
import { PersonNode, SiblingsToggle, Toggle, TreeLayout, TreeNode, ancestorKey, boundsOf, layoutTree, narrowSizes, wideSizes } from './tree-layout';
import { AddAction, tiedName } from './tree-lines';

/** The toggles' classes; the template says what they are for. */
const toggleBase =
  'tree-toggle absolute transition-colors bg-background bg-clip-border border-muted-foreground/50 after:absolute aria-expanded:border-border aria-expanded:bg-background aria-expanded:text-muted-foreground dark:border-muted-foreground/50 dark:bg-card dark:hover:bg-muted aria-expanded:hover:bg-muted aria-expanded:hover:text-foreground dark:aria-expanded:border-border dark:aria-expanded:bg-card dark:aria-expanded:hover:bg-muted';
const branchToggle = `${toggleBase} rounded-full after:-inset-2 after:rounded-full`;
const siblingsToggle = `${toggleBase} rounded-lg after:inset-x-0 after:-inset-y-1`;
/** What each kind of toggle shows or hides, as its label says it. */
const toggleNouns: Record<Direction, string> = { up: 'parents', down: 'children', siblings: 'siblings' };

/** The URL's lists of what is open or closed: people for the first three, families for the last. */
const branchParams = ['up', 'down', 'siblings', 'closed'] as const;

/** What a toggle beside a box is doing: closed, open, reading the branch, or failed to read it. */
type ToggleState = 'closed' | 'open' | 'loading' | 'failed';

/**
 * The person's family tree as an hourglass: their ancestors to the right and their descendants to the left. Every box
 * whose person has parents has a toggle that shows or hides them, and likewise for children on the descendants' side;
 * opening one brings what it shows into view. The tree first shows the root's parents, grandparents and children.
 * Once a branch is opened or closed, the URL lists everyone open as `up` and `down`, lists of person IDs, an empty one
 * saying that nothing is open; someone closed keeps the people open beyond them in the list, so opening them again brings
 * those branches back. Someone with several families has a toggle for each instead, which hides that family's children
 * alone; the URL lists the families closed as `closed`. Over the box of the root and of each ancestor with siblings, once
 * a parent of theirs is drawn, or under it for a mother, a second toggle counts the siblings and shows or hides them as
 * rows beyond it; the URL lists those people as `siblings`, and with no list none are shown. Reset drops all these lists,
 * which shows the first branches again. Clicking a box opens a
 * card about the person, which re-roots the tree on them. On a phone the boxes are narrower.
 */
@Component({
  imports: [LoadFailed, MissingRecord, HlmButton, HlmButtonGroupImports, HlmTooltip, NgIcon, PanZoom, PanZoomContent, TreeBox],
  providers: [
    provideIcons({ lucidePlus, lucideMinus, lucideMaximize, lucideLocateFixed, lucideRotateCcw, lucideUserPlus }),
  ],
  templateUrl: './tree.page.html',
  host: { class: 'block' },
})
export class TreePage {
  protected readonly session = inject(SessionService);
  private readonly api = inject(ApiService);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  private readonly dialogs = inject(HlmDialogService);
  private readonly injector = inject(Injector);
  private readonly host: HTMLElement = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;
  /** Whether the boxes are narrow ones: on a phone, at the width where the app's sidebar becomes a drawer. */
  protected readonly narrow = inject(HlmSidebarService).isMobile;
  /** Fires when a parent has been added, so every part of the tree loads again. */
  private readonly saved = new Subject<void>();
  /** Fires when the user asks after a failed load. */
  protected readonly retry = new Subject<void>();

  protected readonly state = loadByRoute(
    (params) => {
      const id = params.get('personId') ?? '';
      return forkJoin({
        pedigree: this.api.pedigree(id, rootAncestorGenerations),
        descendants: this.api.descendants(id, rootDescendantGenerations),
      }).pipe(
        tap(({ pedigree }) => {
          // A merged person's address answers with the tree of the person kept: the address follows, without the
          // query, whose IDs are the old tree's.
          if (pedigree.rootPersonId !== id) {
            void this.router.navigate(['/persons', pedigree.rootPersonId, 'tree'], { replaceUrl: true });
          }
        }),
        // That tree is drawn once the address names it, so it is centred as any tree opened.
        filter(({ pedigree }) => pedigree.rootPersonId === id),
      );
    },
    merge(this.saved, this.retry),
  );
  protected readonly ready = readyValue(this.state);

  private readonly query = toSignal(this.route.queryParamMap);
  /** The people whose parents are shown: the URL's list, or with none the first draw's. */
  private readonly up = computed(() => {
    const query = this.query();
    const tree = this.ready();
    return query?.has('up') ? parseIds(query.get('up')) : tree ? firstOpenUp(tree.pedigree) : [];
  });
  /** The people whose children are shown, likewise. */
  private readonly down = computed(() => {
    const query = this.query();
    const tree = this.ready();
    return query?.has('down') ? parseIds(query.get('down')) : tree ? firstOpenDown(tree.descendants) : [];
  });
  /** The people whose siblings are shown: the URL's list, the first draw showing none. */
  private readonly siblings = computed(() => parseIds(this.query()?.get('siblings')));
  /** The families whose children are hidden, of people with several who are open, by `familyKey`. */
  private readonly closed = computed(() => parseIds(this.query()?.get('closed')));
  /** The people open in each direction. */
  private readonly open: Record<Direction, () => string[]> = { up: this.up, down: this.down, siblings: this.siblings };
  protected readonly branchToggle = branchToggle;
  protected readonly siblingsToggle = siblingsToggle;
  /** Whether the tree shows its first branches, the URL listing none. */
  protected readonly firstBranches = computed(() => !branchParams.some((param) => this.query()?.has(param)));
  private readonly charts = new TreeCharts(
    (id) => this.api.pedigree(id, ancestorStep),
    (id) => this.api.descendants(id, descendantStep),
    (id) => this.api.treeSiblings(id),
  );

  /** The root's ancestors, as far as the open people show them. */
  private readonly slots = computed(() => {
    const tree = this.ready();
    return tree ? graftAncestors(tree.pedigree, this.charts.ancestors(), new Set(this.up())) : null;
  });
  protected readonly layout = computed(() => {
    const tree = this.ready();
    const slots = this.slots();
    if (!tree || !slots) {
      return null;
    }
    const descendants = graftDescendants(tree.descendants.root, this.charts.descendants(), new Set(this.down()), new Set(this.closed()));
    const siblings = treeSiblingRows(slots, this.charts.siblings(), new Set(this.siblings()));
    return layoutTree(slots, descendants, this.session.canEdit(), siblings, this.narrow() ? narrowSizes : wideSizes);
  });
  protected readonly rootName = computed(() => {
    const root = this.ready()?.pedigree.slots.find((s) => s.number === 1);
    return root ? relatedName(root) : unnamedPersonName;
  });

  private readonly panZoom = viewChild(PanZoom);
  private readonly top = viewChild<ElementRef<HTMLElement>>('top');
  private readonly bottom = viewChild<ElementRef<HTMLElement>>('bottom');
  /** The height of the Reset branches button's row floating over the tree's top, which the tree can scroll out from under. */
  protected readonly topHeight = signal(0);
  /** The height of the view's buttons' row floating over the tree's bottom, likewise. */
  protected readonly bottomHeight = signal(0);
  /** The root the view was last centred on, so reading more of the same tree leaves the view where it is. */
  private centred: string | null = null;
  /**
   * The box the view holds still when the tree is laid out again: the last one whose branch was opened or closed or
   * that a parent was added to, else the root.
   */
  private held = ancestorKey(1);
  /** The layout drawn before the one now, to find where the held box was. */
  private drawn: TreeLayout | null = null;

  constructor() {
    namePageWhenLoaded(this.state, 'personId', () => this.rootName());
    effect((onCleanup) => {
      const top = this.top()?.nativeElement;
      const bottom = this.bottom()?.nativeElement;
      if (!top || !bottom || typeof ResizeObserver === 'undefined') {
        return;
      }
      const observer = new ResizeObserver(() => {
        this.topHeight.set(top.offsetHeight);
        this.bottomHeight.set(bottom.offsetHeight);
      });
      observer.observe(top);
      observer.observe(bottom);
      onCleanup(() => observer.disconnect());
    });
    effect(() => {
      const tree = this.ready();
      const slots = this.slots();
      if (!tree || !slots) {
        return;
      }
      const up = ancestorsToRead(tree.pedigree, this.charts.ancestors(), this.up());
      const down = descendantsToRead(tree.descendants.root, this.charts.descendants(), this.down());
      const siblings = siblingsToRead(slots, new Set(this.siblings()));
      untracked(() => this.charts.want(up, down, siblings));
    });
    // Centres a root on the view the first time its tree is drawn in full, and from then on holds the held box still
    // each time the tree is laid out again.
    effect(() => {
      const layout = this.layout();
      const panZoom = this.panZoom();
      const rootId = this.ready()?.pedigree.rootPersonId ?? null;
      const before = this.drawn;
      this.drawn = layout;
      if (!layout || !panZoom || !rootId) {
        // A tree that stops being drawn is centred again when it next is, on a view of its own.
        this.centred = null;
        this.held = ancestorKey(1);
        return;
      }
      if (rootId !== this.centred) {
        // Wait for the branches the URL opens, which move the root as they arrive.
        if (this.charts.pending().size > 0) {
          return;
        }
        this.centred = rootId;
        this.held = ancestorKey(1);
        afterNextRender(() => panZoom.centreOn(centreOf(layout, ancestorKey(1))!), { injector: this.injector });
        return;
      }
      if (!before || before === layout) {
        return;
      }
      // Laying out again moves every box, so the held one goes back to where it was in the viewport. The view still
      // shows the old layout here, so that is where its box is now.
      const key = centreOf(before, this.held) && centreOf(layout, this.held) ? this.held : ancestorKey(1);
      const after = centreOf(layout, key)!;
      if (layout.root.width !== before.root.width) {
        // The window has gone between a phone's width and a wider one, as when a phone is turned: where the box was in
        // the old window says nothing of the new one, so it goes to the centre, which a resize keeps.
        afterNextRender(() => panZoom.centreOn(after), { injector: this.injector });
        return;
      }
      const at = panZoom.viewportPoint(centreOf(before, key)!);
      // Then what has come into the tree, a branch opened or a parent added, is brought into view, the held box kept in it.
      const known = new Set(before.nodes.map((n) => n.key));
      const arrived = boundsOf(layout.nodes.filter((n) => !known.has(n.key)));
      const kept = layout.nodes.find((n) => n.key === key)!;
      this.keepFocus(layout);
      afterNextRender(
        () => {
          panZoom.placeAt(after, at);
          if (arrived) {
            panZoom.reveal(arrived, kept);
          }
        },
        { injector: this.injector },
      );
    });
    this.saved.subscribe(() => this.charts.refresh(this.up(), this.down(), this.siblings()));
  }

  /**
   * Moves the focus on to the first family's toggle when the one that has it is about to go: someone with several
   * families has a toggle of their own only until they are drawn, and whoever pressed it would lose their place.
   */
  private keepFocus(layout: TreeLayout): void {
    const button = document.activeElement;
    if (!button?.matches('.tree-toggle[data-direction="down"]') || !this.host.contains(button)) {
      return;
    }
    const at = layout.nodes.findIndex((n) => n.key === button.closest<HTMLElement>('.tree-node')?.dataset['key']);
    if (at < 0 || layout.nodes[at].toggles.some((t) => t.direction === 'down')) {
      return;
    }
    // A person's partners are the first after them to have such a toggle.
    const next = layout.nodes.slice(at).find((n) => n.toggles.some((t) => t.family));
    if (next) {
      afterNextRender(
        () => this.host.querySelector<HTMLElement>(`[data-key="${next.key}"] .tree-toggle`)?.focus({ preventScroll: true }),
        { injector: this.injector },
      );
    }
  }

  protected toggleState(toggle: Toggle): ToggleState {
    if (toggle.open) {
      return 'open';
    }
    // A family's children were read with the person's, so there is nothing to wait for.
    if (toggle.family) {
      return 'closed';
    }
    const id = toggle.person.personId;
    if (this.charts.hasFailed(toggle.direction, id)) {
      return 'failed';
    }
    return this.open[toggle.direction]().includes(id) ? 'loading' : 'closed';
  }

  protected toggleLabel(toggle: Toggle): string {
    const whose = relativesOf(toggle);
    const what = toggleNouns[toggle.direction];
    switch (this.toggleState(toggle)) {
      case 'open':
        return `Hide ${what} of ${whose}`;
      case 'failed':
        return `Could not load the ${what} of ${whose}. Try again.`;
      default:
        return toggle.direction === 'siblings' ? `${showSiblings(toggle)} of ${whose}` : `Show ${what} of ${whose}`;
    }
  }

  /** What the siblings toggle reads: "Show 3 siblings" or "Hide siblings", and "Try again" when they could not be read. */
  protected siblingsText(toggle: SiblingsToggle): string {
    switch (this.toggleState(toggle)) {
      case 'open':
        return 'Hide siblings';
      case 'failed':
        return 'Try again';
      default:
        return showSiblings(toggle);
    }
  }

  protected toggle(node: TreeNode, toggle: Toggle): void {
    this.held = node.key;
    if (toggle.family) {
      this.setBranches({ closed: formatIds(toggled(this.closed(), toggle.family.key)) || null });
      return;
    }
    const id = toggle.person.personId;
    if (this.toggleState(toggle) === 'failed') {
      this.charts.retry(toggle.direction, id);
      return;
    }
    this.setOpen(toggle.direction, toggled(this.open[toggle.direction](), id));
  }

  /** Shows the tree's first branches again, holding the root where it is in the view. */
  protected reset(): void {
    this.held = ancestorKey(1);
    this.setBranches({ up: null, down: null, siblings: null, closed: null });
  }

  /**
   * Keeps the people open in one direction in the URL. An empty list of siblings is left out, as it is what the first
   * draw shows.
   */
  private setOpen(direction: Direction, ids: string[]): void {
    this.setBranches({ [direction]: direction === 'siblings' && ids.length === 0 ? null : formatIds(ids) });
  }

  /** Changes what the URL says is open or closed, a null taking that list out of it, and adds nothing to the history. */
  private setBranches(queryParams: Partial<Record<(typeof branchParams)[number], string | null>>): void {
    void this.router.navigate([], { relativeTo: this.route, queryParams, queryParamsHandling: 'merge', replaceUrl: true });
  }

  /** Centres the tree on another person with their first branches open, or the view on the person it is centred on now. */
  protected reroot(personId: string): void {
    if (personId === this.ready()?.pedigree.rootPersonId) {
      this.centreOnRoot();
      return;
    }
    void this.router.navigate(['/persons', personId, 'tree']);
  }

  /** Brings a box whose card has opened into view, so the card, which stands by the box, has room. */
  protected show(node: PersonNode): void {
    this.panZoom()?.reveal(node, node);
  }

  protected readonly zoomPercent = computed(() => Math.round((this.panZoom()?.zoom() ?? 1) * 100));

  protected zoomIn(): void {
    this.panZoom()?.zoomIn();
  }

  protected zoomOut(): void {
    this.panZoom()?.zoomOut();
  }

  /** Zooms back to full size about the centre of the view, so what is in the middle stays there. */
  protected resetZoom(): void {
    this.panZoom()?.zoomTo(1);
  }

  protected fit(): void {
    this.panZoom()?.fit();
  }

  protected centreOnRoot(): void {
    const layout = this.layout();
    if (layout) {
      this.panZoom()?.centreOn(centreOf(layout, ancestorKey(1))!);
    }
  }

  protected add(action: AddAction): void {
    this.held = ancestorKey(Math.floor(action.slot / 2));
    openEditDialog(
      this.dialogs,
      RelativeDialog,
      { personId: action.personId, personName: action.personName, relation: 'parent' },
      () => {
        // Someone who had no parents may not be open, and the new parent is drawn only when they are.
        if (!this.up().includes(action.personId)) {
          this.setOpen('up', [...this.up(), action.personId]);
        }
        this.saved.next();
      },
    );
  }
}

/** The list without `id` when it holds it, or else with it at the end. */
function toggled(ids: readonly string[], id: string): string[] {
  return ids.includes(id) ? ids.filter((i) => i !== id) : [...ids, id];
}

/**
 * Whose relatives a toggle is for: "Walter Venthorpe", or for one of several families "Walter Venthorpe and Mabel
 * Aldren" or "Walter Venthorpe with no other parent recorded". A family through a possible match names both people of it:
 * "Mabel Aldren and Walter Pell, possibly the same person as Walter Venthorpe".
 */
function relativesOf({ person, family }: Toggle): string {
  const name = tiedName(person, family?.throughMatch);
  if (family?.coParents.length === 0) {
    return family.throughMatch ? `${name}, with no other parent recorded` : `${name} with no other parent recorded`;
  }
  const others = (family?.coParents ?? []).map(relatedName);
  return joinedList(family?.throughMatch ? [...others, name] : [name, ...others]);
}

/** "Show 3 siblings", by the number the toggle counts. */
function showSiblings({ count }: SiblingsToggle): string {
  return `Show ${countText(count, 'sibling')}`;
}

/** The centre of the box with `key` in `layout`, or null when it has none. */
function centreOf(layout: TreeLayout, key: string): Point | null {
  const node = layout.nodes.find((n) => n.key === key);
  return node ? { x: node.x + node.width / 2, y: node.y + node.height / 2 } : null;
}
