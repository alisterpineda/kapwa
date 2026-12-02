import { Component, computed, inject } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { HlmButton } from '@spartan-ng/helm/button';
import { ApiService } from '../core/api.service';
import { PedigreeSlotView } from '../core/models';
import { sexLabel, unnamedPersonName } from '../core/labels';
import { LoadFailed } from '../core/load-failed';
import { RecordRef } from '../core/record-ref';
import { loadByRoute, namePageWhenLoaded, readyValue } from '../core/route-load';

interface Box {
  number: number;
  column: number;
  row: string;
  slot: PedigreeSlotView | null;
}

const generations = 4;
const boxCount = 2 ** generations - 1;

@Component({
  imports: [LoadFailed, RouterLink, RecordRef, HlmButton],
  templateUrl: './pedigree.page.html',
})
export class PedigreePage {
  protected readonly sexLabel = sexLabel;
  protected readonly unnamedPersonName = unnamedPersonName;
  private readonly api = inject(ApiService);
  private readonly router = inject(Router);
  private readonly params = toSignal(inject(ActivatedRoute).paramMap);

  protected readonly treeId = () => this.params()?.get('treeId') ?? '';
  protected readonly state = loadByRoute((params) =>
    this.api.pedigree(params.get('treeId') ?? '', params.get('personId') ?? ''),
  );
  protected readonly readyPedigree = readyValue(this.state);

  /** The grid's tracks: a column per generation and a row per box of the last one. */
  protected readonly columns = `repeat(${generations}, minmax(8em, 1fr))`;
  protected readonly rows = `repeat(${2 ** (generations - 1)}, minmax(3.5em, auto))`;

  /** Every box in ahnentafel order, each placed in the grid, empty where no ancestor is known. */
  protected readonly boxes = computed<Box[]>(() => {
    const slots = new Map((this.readyPedigree()?.slots ?? []).map((s) => [s.number, s]));
    return Array.from({ length: boxCount }, (_, index) => {
      const number = index + 1;
      const generation = Math.floor(Math.log2(number));
      const span = 2 ** (generations - 1 - generation);
      const position = number - 2 ** generation;
      return {
        number,
        column: generation + 1,
        row: `${position * span + 1} / span ${span}`,
        slot: slots.get(number) ?? null,
      };
    });
  });

  protected readonly rootName = computed(
    () => this.readyPedigree()?.slots.find((s) => s.number === 1)?.untrusted.nameAsWritten ?? unnamedPersonName,
  );

  constructor() {
    namePageWhenLoaded(this.state, 'personId', () => this.rootName());
  }

  protected reroot(personId: string): void {
    void this.router.navigate(['/trees', this.treeId(), 'persons', personId, 'pedigree']);
  }
}
