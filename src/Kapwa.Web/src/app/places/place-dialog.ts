import { Component, afterNextRender, computed, inject, signal, viewChild } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { FormArray, FormControl, FormGroup, ReactiveFormsModule } from '@angular/forms';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideMapPin, lucidePlus } from '@ng-icons/lucide';
import { BrnDialogRef, injectBrnDialogContext } from '@spartan-ng/brain/dialog';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmFieldImports } from '@spartan-ng/helm/field';
import { HlmInput } from '@spartan-ng/helm/input';
import { HlmSkeleton } from '@spartan-ng/helm/skeleton';
import { HlmTextarea } from '@spartan-ng/helm/textarea';
import { switchMap } from 'rxjs';
import { EditService } from '../core/edit.service';
import { Coordinates } from '../core/models';
import { Site } from '../core/site';
import { EditDialog, trackChanges } from '../edit/dialog-changes';
import { EditDialogShell } from '../edit/edit-dialog-shell';
import { existingPlace } from '../edit/place-choice';
import { PlacePicker } from '../edit/place-picker';
import { SaveState, textOrNull } from '../edit/save-state';
import { CoordinatePickerMap } from '../maps/coordinate-picker-map';
import type { MapPoint } from '../maps/map-canvas';
import { pointOf, readDegrees } from './coordinates';

/** The place being edited, or nothing for a new one. `parent` starts the picker. */
export interface PlaceContext {
  place?: { id: string; name: string; alternativeNames: string[]; notes: string | null; parent: { id: string; name: string } | null } & Coordinates;
}

/**
 * Creates a place, or renames one, moves it under another and edits its coordinates and notes. Closes with the place's ID once the server has saved it,
 * which is the new place's ID for a new one.
 */
@Component({
  selector: 'app-place-dialog',
  imports: [ReactiveFormsModule, NgIcon, EditDialogShell, PlacePicker, CoordinatePickerMap, HlmButton, HlmFieldImports, HlmInput, HlmSkeleton, HlmTextarea],
  providers: [provideIcons({ lucideMapPin, lucidePlus })],
  template: `
    <app-edit-dialog-shell
      [title]="context.place ? 'Edit place' : 'New place'"
      [message]="message()"
      [saving]="saving()"
      (saved)="save($event)"
      (cancelled)="ref.close(undefined)"
    >
      <div class="contents" [formGroup]="form">
        <hlm-field>
          <label hlmFieldLabel for="place-name">Name</label>
          <input hlmInput id="place-name" type="text" formControlName="name" [forceInvalid]="showBlankName()" />
          @if (showBlankName()) {
            <hlm-field-error forceShow>Enter a name.</hlm-field-error>
          }
        </hlm-field>
        <fieldset hlmFieldSet class="gap-3" role="group" aria-labelledby="place-other-names-label">
          <div class="flex items-center justify-between gap-2">
            <legend hlmFieldLegend variant="label" id="place-other-names-label" class="mb-0">Other names</legend>
            <button hlmBtn type="button" variant="ghost" size="xs" (click)="addOther()">
              <ng-icon name="lucidePlus" data-icon="inline-start" aria-hidden="true" />
              <span>Add another name</span>
            </button>
          </div>
          @if (others.controls.length > 0) {
            <div formArrayName="others" class="grid gap-2">
              @for (other of others.controls; track other; let i = $index) {
                <div class="flex items-center gap-1.5">
                  <input hlmInput class="flex-1" type="text" aria-label="Other name" [formControlName]="i" />
                  <button hlmBtn type="button" variant="ghost" size="sm" (click)="makeMain(i)">Make main</button>
                  <button hlmBtn type="button" variant="ghost" size="sm" class="hover:text-destructive" aria-label="Remove other name" (click)="removeOther(i)">Remove</button>
                </div>
              }
            </div>
          }
        </fieldset>
        <app-place-picker label="Inside" />
        <!-- Plain text boxes: a number box reads what it cannot parse as blank, and phones' decimal keypad may have no minus sign. -->
        <div class="grid gap-3">
          <div class="grid items-start gap-4 sm:grid-cols-2">
            <hlm-field>
              <label hlmFieldLabel for="place-latitude">Latitude</label>
              <input hlmInput id="place-latitude" type="text" autocomplete="off" aria-describedby="place-coordinates-hint" formControlName="latitude" [forceInvalid]="!!latitudeError()" />
              @if (latitudeError(); as error) {
                <hlm-field-error forceShow>{{ error }}</hlm-field-error>
              }
            </hlm-field>
            <hlm-field>
              <label hlmFieldLabel for="place-longitude">Longitude</label>
              <input hlmInput id="place-longitude" type="text" autocomplete="off" aria-describedby="place-coordinates-hint" formControlName="longitude" [forceInvalid]="!!longitudeError()" />
              @if (longitudeError(); as error) {
                <hlm-field-error forceShow>{{ error }}</hlm-field-error>
              }
            </hlm-field>
          </div>
          <div class="flex flex-wrap items-center justify-between gap-2">
            <p hlmFieldDescription id="place-coordinates-hint">In decimal degrees, negative for south and west.</p>
            @if (site.maps().enabled) {
              <button hlmBtn type="button" variant="outline" size="sm" [attr.aria-expanded]="picking()" (click)="picking.set(!picking())">
                <ng-icon name="lucideMapPin" data-icon="inline-start" aria-hidden="true" />
                <span>Pick on map</span>
              </button>
            }
          </div>
          @if (picking()) {
            <!-- Loaded with the map code, which a dialog no one picks in has no use for. -->
            @defer (on immediate) {
              <app-coordinate-picker-map [point]="point()" (picked)="pick($event)" />
            } @placeholder {
              <div hlmSkeleton class="h-64"></div>
            } @error {
              <p class="text-sm text-muted-foreground">Could not load the map.</p>
            }
          }
        </div>
        <hlm-field>
          <label hlmFieldLabel for="place-notes">Notes</label>
          <textarea hlmTextarea id="place-notes" rows="3" formControlName="notes"></textarea>
        </hlm-field>
      </div>
    </app-edit-dialog-shell>
  `,
})
export class PlaceDialog implements EditDialog {
  private readonly edits = inject(EditService);
  protected readonly ref = inject<BrnDialogRef<string>>(BrnDialogRef);
  protected readonly context = injectBrnDialogContext<PlaceContext>();
  private readonly picker = viewChild.required(PlacePicker);

  protected readonly others = new FormArray(
    (this.context.place?.alternativeNames ?? []).map((name) => new FormControl(name, { nonNullable: true })),
  );

  protected readonly form = new FormGroup({
    name: new FormControl(this.context.place?.name ?? '', { nonNullable: true }),
    others: this.others,
    notes: new FormControl(this.context.place?.notes ?? '', { nonNullable: true }),
    latitude: new FormControl(this.context.place?.latitude?.toString() ?? '', { nonNullable: true }),
    longitude: new FormControl(this.context.place?.longitude?.toString() ?? '', { nonNullable: true }),
  });

  /** Whether Save was pressed while the name is blank. */
  protected readonly showBlankName = signal(false);
  /** What was wrong with each coordinate when Save was pressed. */
  protected readonly latitudeError = signal<string | null>(null);
  protected readonly longitudeError = signal<string | null>(null);

  protected readonly site = inject(Site);
  /** Whether the map to pick the coordinates on is open. */
  protected readonly picking = signal(false);
  private readonly typedLatitude = toSignal(this.form.controls.latitude.valueChanges, { initialValue: this.form.controls.latitude.value });
  private readonly typedLongitude = toSignal(this.form.controls.longitude.valueChanges, { initialValue: this.form.controls.longitude.value });
  /** Where the coordinates typed are, or null while they are not a whole pair. */
  protected readonly point = computed(() =>
    pointOf({ latitude: readDegrees(this.typedLatitude(), 90) ?? null, longitude: readDegrees(this.typedLongitude(), 180) ?? null }),
  );

  private readonly write = new SaveState();
  protected readonly saving = this.write.saving;
  protected readonly message = this.write.message;
  readonly changes = trackChanges(() => {
    const { name, notes, others, latitude, longitude } = this.form.getRawValue();
    // A box added for another name and left empty is nothing entered.
    return { name, notes, latitude, longitude, others: others.filter((other) => other.trim() !== ''), parent: this.picker().entered() };
  }, this.write.saving);

  constructor() {
    const parent = this.context.place?.parent;
    afterNextRender(() => this.picker().value.set(parent ? existingPlace(parent.id, parent.name) : null));
  }

  protected addOther(): void {
    this.others.push(new FormControl('', { nonNullable: true }));
  }

  protected removeOther(index: number): void {
    this.others.removeAt(index);
  }

  /** Swaps the other name with the main name; nothing is sent until Save. */
  protected makeMain(index: number): void {
    const other = this.others.at(index);
    const main = this.form.controls.name;
    const mainName = main.value;
    main.setValue(other.value);
    other.setValue(mainName);
  }

  /** Fills in the coordinates of the point picked on the map. */
  protected pick({ latitude, longitude }: MapPoint): void {
    this.form.patchValue({ latitude: latitude.toString(), longitude: longitude.toString() });
    this.latitudeError.set(null);
    this.longitudeError.set(null);
  }

  protected save(event: Event): void {
    event.preventDefault();
    const { name: typed, notes: typedNotes, latitude: typedLatitude, longitude: typedLongitude } = this.form.getRawValue();
    const name = textOrNull(typed);
    this.showBlankName.set(name === null);
    const coordinates = this.readCoordinates(typedLatitude, typedLongitude);
    if (name === null || !coordinates) {
      return;
    }
    const alternativeNames = this.others.getRawValue().flatMap((other) => textOrNull(other) ?? []);
    const notes = textOrNull(typedNotes);
    const place = this.context.place;
    const parent = this.picker().resolve();
    if (place) {
      this.write.run(
        parent.pipe(switchMap((parentPlaceId) => this.edits.updatePlace(place.id, { name, parentPlaceId, alternativeNames, notes, ...coordinates }))),
        () => this.ref.close(place.id),
      );
    } else {
      this.write.run(
        parent.pipe(switchMap((parentPlaceId) => this.edits.createPlace({ name, parentPlaceId, alternativeNames, notes, ...coordinates }))),
        ({ id }) => this.ref.close(id),
      );
    }
  }

  /** The coordinates typed, or null when they cannot be saved, with what is wrong shown at each box. */
  private readCoordinates(typedLatitude: string, typedLongitude: string): Coordinates | null {
    const latitude = readDegrees(typedLatitude, 90);
    const longitude = readDegrees(typedLongitude, 180);
    this.latitudeError.set(
      latitude === undefined
        ? 'Enter a latitude from -90 to 90.'
        : latitude === null && typeof longitude === 'number'
          ? 'Enter a latitude too, or clear the longitude.'
          : null,
    );
    this.longitudeError.set(
      longitude === undefined
        ? 'Enter a longitude from -180 to 180.'
        : longitude === null && typeof latitude === 'number'
          ? 'Enter a longitude too, or clear the latitude.'
          : null,
    );
    if (latitude === undefined || longitude === undefined || (latitude === null) !== (longitude === null)) {
      return null;
    }
    return { latitude, longitude };
  }
}
