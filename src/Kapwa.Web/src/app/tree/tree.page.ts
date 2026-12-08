import { Component, ElementRef, Injector, afterNextRender, computed, effect, inject, signal, untracked, viewChild } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideChevronLeft, lucideChevronRight, lucideLocateFixed, lucideMaximize, lucideMinus, lucidePlus, lucideUserPlus } from '@ng-icons/lucide';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmDialogService } from '@spartan-ng/helm/dialog';
import { Subject, forkJoin } from 'rxjs';
import { ApiService } from '../core/api.service';
import { unnamedPersonName } from '../core/labels';
import { LoadFailed } from '../core/load-failed';
import { RecordRef } from '../core/record-ref';
import { loadByRoute, namePageWhenLoaded, readyValue } from '../core/route-load';
import { openEditDialog } from '../edit/open-dialog';
import { relatedName } from '../persons/person-lines';
import { RelativeDialog } from '../persons/relative-dialog';
import { PanZoom, PanZoomContent } from './pan-zoom';
import { TreeBox } from './tree-box';
import {
  TreeCharts,
  ancestorStep,
  descendantStep,
  formatIds,
  graftAncestors,
  graftDescendants,
  parentsRead,
  parseIds,
  rootAncestorGenerations,
  rootDescendantGenerations,
} from './tree-data';
import { PersonNode, Toggle, layoutTree } from './tree-layout';
import { AddAction } from './tree-lines';

/** What a toggle beside a box is doing: closed, open, reading the branch, or failed to read it. */
type ToggleState = 'closed' | 'open' | 'loading' | 'failed';

/**
 * The person's family tree as an hourglass: their ancestors to the right and their descendants to the left. Each end
 * of a branch whose people go further has a toggle that reads and shows more, and the toggles left open are kept in
 * the URL as `up` and `down`, lists of person IDs. Clicking a box re-roots the tree on that person.
 */
@Component({
  imports: [LoadFailed, RouterLink, RecordRef, HlmButton, NgIcon, PanZoom, PanZoomContent, TreeBox],
  providers: [provideIcons({ lucideChevronLeft, lucideChevronRight, lucidePlus, lucideMinus, lucideMaximize, lucideLocateFixed, lucideUserPlus })],
  templateUrl: './tree.page.html',
  host: { class: 'block' },
})
export class TreePage {
  private readonly api = inject(ApiService);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  private readonly dialogs = inject(HlmDialogService);
  private readonly injector = inject(Injector);
  /** Fires when a parent has been added, so every part of the tree loads again. */
  private readonly saved = new Subject<void>();

  protected readonly state = loadByRoute(
    (params) => {
      const id = params.get('personId') ?? '';
      return forkJoin({
        pedigree: this.api.pedigree(id, rootAncestorGenerations),
        descendants: this.api.descendants(id, rootDescendantGenerations),
      });
    },
    this.saved,
  );
  protected readonly ready = readyValue(this.state);

  private readonly query = toSignal(this.route.queryParamMap);
  private readonly up = computed(() => parseIds(this.query()?.get('up')));
  private readonly down = computed(() => parseIds(this.query()?.get('down')));
  private readonly charts = new TreeCharts(
    (id) => this.api.pedigree(id, ancestorStep),
    (id) => this.api.descendants(id, descendantStep),
  );

  /** The root's ancestors with every open branch grafted in. */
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
    const descendants = graftDescendants(tree.descendants.root, this.charts.descendants(), new Set(this.down()));
    return layoutTree(slots, descendants);
  });
  protected readonly rootName = computed(() => {
    const root = this.ready()?.pedigree.slots.find((s) => s.number === 1);
    return root ? relatedName(root) : unnamedPersonName;
  });

  private readonly panZoom = viewChild(PanZoom);
  private readonly overlay = viewChild<ElementRef<HTMLElement>>('overlay');
  /** The height of the title and buttons floating over the tree, which the tree can scroll out from under. */
  protected readonly overlayHeight = signal(0);
  /** The root the view was last centred on, so reading more of the same tree leaves the view where it is. */
  private centred: string | null = null;

  constructor() {
    namePageWhenLoaded(this.state, 'personId', () => this.rootName());
    effect((onCleanup) => {
      const overlay = this.overlay()?.nativeElement;
      if (!overlay || typeof ResizeObserver === 'undefined') {
        return;
      }
      const observer = new ResizeObserver(() => this.overlayHeight.set(overlay.offsetHeight));
      observer.observe(overlay);
      onCleanup(() => observer.disconnect());
    });
    effect(() => {
      const up = this.up();
      const down = this.down();
      untracked(() => this.charts.want(up, down));
    });
    effect(() => {
      const layout = this.layout();
      const panZoom = this.panZoom();
      const rootId = this.ready()?.pedigree.rootPersonId ?? null;
      // Wait for the branches the URL opens, which move the root as they arrive.
      if (!layout || !panZoom || rootId === this.centred || this.charts.pending().size > 0) {
        return;
      }
      this.centred = rootId;
      afterNextRender(() => panZoom.centreOn(layout.root.x + layout.root.width / 2, layout.root.y + layout.root.height / 2), {
        injector: this.injector,
      });
    });
    this.saved.subscribe(() => this.charts.refresh(this.up(), this.down()));
  }

  protected toggleState(node: PersonNode, toggle: Toggle): ToggleState {
    if (toggle.open) {
      return 'open';
    }
    if (this.charts.hasFailed(toggle.direction, node.person.personId)) {
      return 'failed';
    }
    const ids = toggle.direction === 'up' ? this.up() : this.down();
    return ids.includes(node.person.personId) ? 'loading' : 'closed';
  }

  protected toggleLabel(node: PersonNode, toggle: Toggle): string {
    const name = relatedName(node.person);
    const what = toggle.direction === 'up' ? 'parents' : 'children';
    switch (this.toggleState(node, toggle)) {
      case 'open':
        return `Hide ${what} of ${name}`;
      case 'failed':
        return `Could not load the ${what} of ${name}. Try again.`;
      default:
        return `Show ${what} of ${name}`;
    }
  }

  protected toggle(node: PersonNode, toggle: Toggle): void {
    const id = node.person.personId;
    if (this.toggleState(node, toggle) === 'failed') {
      this.charts.retry(toggle.direction, id);
      return;
    }
    const ids = toggle.direction === 'up' ? this.up() : this.down();
    this.setOpen(toggle.direction, ids.includes(id) ? ids.filter((i) => i !== id) : [...ids, id]);
  }

  /** Keeps the people whose branches are open in one direction in the URL, adding nothing to the history. */
  private setOpen(direction: 'up' | 'down', ids: string[]): void {
    void this.router.navigate([], {
      relativeTo: this.route,
      queryParams: { [direction]: formatIds(ids) },
      queryParamsHandling: 'merge',
      replaceUrl: true,
    });
  }

  protected reroot(personId: string): void {
    void this.router.navigate(['/persons', personId, 'tree']);
  }

  protected readonly zoomPercent = computed(() => Math.round((this.panZoom()?.zoom() ?? 1) * 100));

  protected zoomIn(): void {
    this.panZoom()?.zoomIn();
  }

  protected zoomOut(): void {
    this.panZoom()?.zoomOut();
  }

  protected fit(): void {
    this.panZoom()?.fit();
  }

  protected centreOnRoot(): void {
    const layout = this.layout();
    if (layout) {
      this.panZoom()?.centreOn(layout.root.x + layout.root.width / 2, layout.root.y + layout.root.height / 2);
    }
  }

  protected add(action: AddAction): void {
    // At the last generation a chart read, the new parent would come back only as a closed toggle, so saving opens
    // the person's ancestors too.
    const slots = this.slots();
    const child = Math.floor(action.slot / 2);
    const atEdge = !!slots && !parentsRead(child, slots, this.charts.ancestors(), new Set(this.up()));
    openEditDialog(
      this.dialogs,
      RelativeDialog,
      { personId: action.personId, personName: action.personName, relation: 'parent' },
      () => {
        if (atEdge && !this.up().includes(action.personId)) {
          this.setOpen('up', [...this.up(), action.personId]);
        }
        this.saved.next();
      },
    );
  }
}
