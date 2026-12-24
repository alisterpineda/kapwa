import { Component, computed, inject, signal } from '@angular/core';
import { toObservable } from '@angular/core/rxjs-interop';
import { BrnDialogRef, injectBrnDialogContext } from '@spartan-ng/brain/dialog';
import { HlmAlert } from '@spartan-ng/helm/alert';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmDialogImports } from '@spartan-ng/helm/dialog';
import { catchError, of, switchMap } from 'rxjs';
import { ApiService } from '../core/api.service';
import { sameText } from '../core/dates';
import { EditService } from '../core/edit.service';
import { PlacePageView } from '../core/models';
import { EditDialog, trackChanges } from '../edit/dialog-changes';
import { PlaceChoice } from '../edit/place-choice';
import { PlacePicker } from '../edit/place-picker';
import { SaveState } from '../edit/save-state';
import { countText } from './place-lines';
import { HlmItemImports } from '@spartan-ng/helm/item';

export interface MergePlaceContext {
  placeId: string;
  name: string;
  alternativeNames: string[];
  factCount: number;
  childCount: number;
}

/** The names of a place that the place kept does not already have, ignoring case and accents. */
export function namesThatMove(name: string, alternativeNames: string[], kept: { name: string; alternativeNames: string[] }): string[] {
  const keptNames = [kept.name, ...kept.alternativeNames];
  return [name, ...alternativeNames].filter((n) => !keptNames.some((k) => sameText(n, k)));
}

/**
 * Merges a place into another one the tree already holds: shows the place that stays and what moves to it, and closes
 * with its ID once the merge is done.
 */
@Component({
  selector: 'app-merge-place-dialog',
  imports: [HlmItemImports, HlmAlert, HlmButton, HlmDialogImports, PlacePicker],
  host: { class: 'grid gap-6' },
  template: `
    <hlm-dialog-header>
      <h2 hlmDialogTitle>Merge {{ context.name }} into another place</h2>
      <p hlmDialogDescription>Its facts, places and names move to the place you choose, and this place is removed.</p>
    </hlm-dialog-header>
    <app-place-picker label="Place that stays" [allowNew]="false" [(value)]="chosen" />
    @if (chosen()) {
      @if (loadFailed()) {
        <div hlmAlert variant="destructive" role="alert">The place could not be loaded. Try again.</div>
      } @else if (kept(); as place) {
        <div hlmItem variant="muted" class="kept">
          <div hlmItemContent>
            <span hlmItemTitle>{{ place.untrusted.name }}</span>
            @if (place.ancestors.length > 0) {
              <p hlmItemDescription>In {{ aboveNames() }}</p>
            }
            <p hlmItemDescription class="moves">{{ moves() }}</p>
          </div>
        </div>
      }
    }
    @if (message(); as text) {
      <div hlmAlert variant="destructive" role="alert">{{ text }}</div>
    }
    <hlm-dialog-footer>
      <button hlmBtn type="button" variant="outline" [disabled]="saving()" (click)="ref.close(undefined)">Cancel</button>
      <button hlmBtn type="button" [disabled]="saving() || !kept()" (click)="merge()">Merge</button>
    </hlm-dialog-footer>
  `,
})
export class MergePlaceDialog implements EditDialog {
  private readonly api = inject(ApiService);
  private readonly edits = inject(EditService);
  protected readonly ref = inject<BrnDialogRef<string>>(BrnDialogRef);
  protected readonly context = injectBrnDialogContext<MergePlaceContext>();

  protected readonly chosen = signal<PlaceChoice | null>(null);
  /** The chosen place as the server shows it, once it has loaded. */
  protected readonly kept = signal<PlacePageView | null>(null);
  protected readonly loadFailed = signal(false);

  private readonly write = new SaveState();
  protected readonly saving = this.write.saving;
  protected readonly message = this.write.message;
  /** A merge holds nothing typed, so it is never asked about. */
  readonly changes = trackChanges(() => null, this.write.saving);

  protected readonly aboveNames = computed(() => this.kept()?.ancestors.map((a) => a.untrusted.name).join(', ') ?? '');
  protected readonly moves = computed(() => {
    const place = this.kept();
    if (!place) {
      return '';
    }
    const names = namesThatMove(this.context.name, this.context.alternativeNames, place.untrusted);
    return `Moves ${countText(this.context.factCount, 'fact')}, ${countText(this.context.childCount, 'place')} and ${countText(names.length, 'name')}`;
  });

  constructor() {
    toObservable(this.chosen)
      .pipe(
        switchMap((choice) => {
          this.kept.set(null);
          this.loadFailed.set(false);
          if (choice?.kind !== 'place') {
            return of(null);
          }
          return this.api.place(choice.id).pipe(
            catchError(() => {
              this.loadFailed.set(true);
              return of(null);
            }),
          );
        }),
      )
      .subscribe((place) => this.kept.set(place));
  }

  protected merge(): void {
    const place = this.kept();
    if (place) {
      this.write.run(this.edits.mergePlace(this.context.placeId, place.id), () => this.ref.close(place.id));
    }
  }
}
