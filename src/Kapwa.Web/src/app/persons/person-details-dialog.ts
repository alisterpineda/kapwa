import { Component, afterNextRender, computed, inject, signal, viewChild } from '@angular/core';
import { BrnDialogRef, injectBrnDialogContext } from '@spartan-ng/brain/dialog';
import { HlmAlert } from '@spartan-ng/helm/alert';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmDialogImports } from '@spartan-ng/helm/dialog';
import { ApiService, mediaUrl } from '../core/api.service';
import { MediaView } from '../core/models';
import { EditService } from '../core/edit.service';
import { PersonDetailsFields } from '../edit/person-form';
import { SaveState } from '../edit/save-state';

export interface PersonDetailsContext {
  personId: string;
  sex: string;
  livingStatus: string;
  portraitMediaId: string | null;
}

/** Edits a person's sex, living status and photo. Closes with `true` once the server has saved them. */
@Component({
  selector: 'app-person-details-dialog',
  imports: [PersonDetailsFields, HlmAlert, HlmButton, HlmDialogImports],
  host: { class: 'grid gap-6' },
  template: `
    <hlm-dialog-header>
      <h2 hlmDialogTitle>Edit person</h2>
    </hlm-dialog-header>
    <form class="grid gap-6" novalidate (submit)="save($event)">
      <app-person-details-fields />
      <fieldset class="grid gap-3">
        <legend class="mb-1 text-sm font-medium">Photo</legend>
        <div class="flex flex-wrap gap-3">
          <label class="portrait-choice flex cursor-pointer items-center gap-2 rounded-md border p-2 text-sm">
            <input type="radio" name="portrait" [checked]="portraitMediaId() === null" (change)="portraitMediaId.set(null)" />
            No photo
          </label>
          @if (unlistedPortrait(); as current) {
            <label class="portrait-choice flex cursor-pointer items-center gap-2 rounded-md border p-2 text-sm">
              <input type="radio" name="portrait" [checked]="portraitMediaId() === current" (change)="portraitMediaId.set(current)" />
              <img class="size-16 rounded object-cover" loading="lazy" alt="" [src]="mediaUrl(current)" />
              Current photo
            </label>
          }
          @for (image of images() ?? []; track image.mediaId; let i = $index) {
            <label class="portrait-choice flex cursor-pointer items-center gap-2 rounded-md border p-2 text-sm">
              <input type="radio" name="portrait" [checked]="portraitMediaId() === image.mediaId" (change)="portraitMediaId.set(image.mediaId)" />
              <img class="size-16 rounded object-cover" loading="lazy" alt="" [src]="mediaUrl(image.mediaId)" />
              {{ choiceLabel(image, i) }}
            </label>
          }
        </div>
      </fieldset>
      @if (message(); as text) {
        <div hlmAlert variant="destructive" role="alert">{{ text }}</div>
      }
      <hlm-dialog-footer>
        <button hlmBtn type="button" variant="outline" (click)="ref.close(undefined)">Cancel</button>
        <button hlmBtn type="submit" [disabled]="saving()">Save</button>
      </hlm-dialog-footer>
    </form>
  `,
})
export class PersonDetailsDialog {
  private readonly edits = inject(EditService);
  private readonly api = inject(ApiService);
  protected readonly ref = inject<BrnDialogRef<boolean>>(BrnDialogRef);
  private readonly context = injectBrnDialogContext<PersonDetailsContext>();
  private readonly fields = viewChild.required(PersonDetailsFields);

  private readonly write = new SaveState();
  protected readonly saving = this.write.saving;
  protected readonly message = this.write.message;

  /** The images on citations naming the person, or null until they have loaded. */
  protected readonly images = signal<MediaView[] | null>(null);
  protected readonly portraitMediaId = signal<string | null>(this.context.portraitMediaId);
  /** The photo the person has now when no citation naming them holds it any more, so the dialog still shows what Save keeps. */
  protected readonly unlistedPortrait = computed(() => {
    const current = this.context.portraitMediaId;
    const images = this.images();
    return current && images && !images.some((image) => image.mediaId === current) ? current : null;
  });
  protected readonly mediaUrl = mediaUrl;

  constructor() {
    const { sex, livingStatus } = this.context;
    this.api.personImages(this.context.personId).subscribe((images) => this.images.set(images));
    // The fields exist once the view is built.
    afterNextRender(() => this.fields().set({ sex, livingStatus }));
  }

  /** What a choice is called: its caption, else its file name, else its place in the list. */
  protected choiceLabel(image: MediaView, index: number): string {
    return image.untrusted.caption || image.untrusted.fileName || `Image ${index + 1}`;
  }

  protected save(event: Event): void {
    event.preventDefault();
    this.write.run(this.edits.updatePerson(this.context.personId, { ...this.fields().value(), portraitMediaId: this.portraitMediaId() }), () => this.ref.close(true));
  }
}
