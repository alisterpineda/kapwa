import { Component, computed, inject } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideExternalLink } from '@ng-icons/lucide';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmDialogService } from '@spartan-ng/helm/dialog';
import { Subject } from 'rxjs';
import { ApiService } from '../core/api.service';
import { PedigreeSlotView } from '../core/models';
import { unnamedPersonName } from '../core/labels';
import { LoadFailed } from '../core/load-failed';
import { RecordRef } from '../core/record-ref';
import { loadByRoute, namePageWhenLoaded, readyValue } from '../core/route-load';
import { openEditDialog } from '../edit/open-dialog';
import { lifeYears, relatedName } from '../persons/person-lines';
import { RelativeDialog } from '../persons/relative-dialog';
import { AddAction, addActions, boxName } from './pedigree-lines';

/** Where a cell sits in the chart's grid: a column per generation and a row per slot of the last one. */
interface Place {
  column: number;
  row: string;
}

/** A person's box. */
interface BoxCell extends Place {
  kind: 'box';
  number: number;
  slot: PedigreeSlotView;
  name: string;
  years: string;
  counts: string;
  edge: string;
  /** Whether a parent of this person is in the chart, so a line leaves the box towards the parents. */
  hasParents: boolean;
}

/** An action that adds the parent or parents a slot is missing. */
interface AddCell extends Place {
  kind: 'add';
  action: AddAction;
}

type Cell = BoxCell | AddCell;

const generations = 4;
const rowCount = 2 ** (generations - 1);

const sexEdges: Record<string, string> = {
  male: 'border-l-sky-700',
  female: 'border-l-rose-700',
};

/** The box's last line: the birthplace and how many of the person's conclusions are cited. */
function countsLine(slot: PedigreeSlotView): string {
  const conclusions = slot.conclusions ?? 0;
  if (conclusions === 0) {
    return 'No conclusions yet';
  }
  const cited = `${slot.cited ?? 0} of ${conclusions} cited`;
  return slot.birthPlace ? `b. ${slot.birthPlace.name} · ${cited}` : cited;
}

/**
 * Where a run of sibling slots sits, from the first slot's number: the generation's column, and the rows the slots
 * share of the chart, each slot as many rows as the last generation has boxes for it.
 */
function placeOf(first: number, slotCount: number): Place {
  const generation = Math.floor(Math.log2(first));
  const span = rowCount / 2 ** generation;
  return { column: generation + 1, row: `${(first - 2 ** generation) * span + 1} / span ${span * slotCount}` };
}

@Component({
  imports: [LoadFailed, RouterLink, RecordRef, HlmButton, NgIcon],
  providers: [provideIcons({ lucideExternalLink })],
  templateUrl: './pedigree.page.html',
  styleUrl: './pedigree.page.css',
})
export class PedigreePage {
  protected readonly unnamedPersonName = unnamedPersonName;
  private readonly api = inject(ApiService);
  private readonly router = inject(Router);
  private readonly dialogs = inject(HlmDialogService);
  /** Fires when a parent has been added, so the chart loads again. */
  private readonly saved = new Subject<void>();

  protected readonly state = loadByRoute((params) => this.api.pedigree(params.get('personId') ?? ''), this.saved);
  protected readonly readyPedigree = readyValue(this.state);

  /** The grid's tracks: a column per generation and a row per box of the last one. */
  protected readonly columns = `repeat(${generations}, minmax(0, 1fr))`;
  protected readonly rows = `repeat(${rowCount}, minmax(5rem, auto))`;

  /** Every filled slot as a box, in ahnentafel order, and every add action, each placed in the grid. */
  protected readonly cells = computed<Cell[]>(() => {
    const slots = this.readyPedigree()?.slots ?? [];
    const numbers = new Set(slots.map((s) => s.number));
    const boxes = [...slots]
      .sort((a, b) => a.number - b.number)
      .map((slot): BoxCell => ({
        kind: 'box',
        number: slot.number,
        slot,
        name: boxName(slot, slots),
        years: lifeYears(slot.life) ?? 'Dates not recorded',
        counts: countsLine(slot),
        edge: sexEdges[slot.sex ?? ''] ?? 'border-l-muted-foreground',
        hasParents: numbers.has(slot.number * 2) || numbers.has(slot.number * 2 + 1),
        ...placeOf(slot.number, 1),
      }));
    const adds = addActions(slots).map((action): AddCell => {
      return { kind: 'add', action, ...placeOf(action.first, action.last - action.first + 1) };
    });
    return [...boxes, ...adds];
  });

  protected readonly rootName = computed(() => {
    const root = this.readyPedigree()?.slots.find((s) => s.number === 1);
    return root ? relatedName(root) : unnamedPersonName;
  });

  constructor() {
    namePageWhenLoaded(this.state, 'personId', () => this.rootName());
  }

  protected reroot(personId: string): void {
    void this.router.navigate(['/persons', personId, 'pedigree']);
  }

  protected add(action: AddAction): void {
    openEditDialog(
      this.dialogs,
      RelativeDialog,
      { personId: action.personId, personName: action.personName, relation: 'parent' },
      () => this.saved.next(),
    );
  }
}
