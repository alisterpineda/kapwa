import { Component, DestroyRef, computed, inject, signal, viewChild } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideFileImage, lucideSearch } from '@ng-icons/lucide';
import { BrnDialogRef, injectBrnDialogContext } from '@spartan-ng/brain/dialog';
import { HlmAlertImports } from '@spartan-ng/helm/alert';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmDialogImports } from '@spartan-ng/helm/dialog';
import { HlmFieldImports } from '@spartan-ng/helm/field';
import { HlmInput } from '@spartan-ng/helm/input';
import { HlmInputGroupImports } from '@spartan-ng/helm/input-group';
import {
  BehaviorSubject,
  Observable,
  catchError,
  debounceTime,
  distinctUntilChanged,
  firstValueFrom,
  map,
  merge,
  of,
  startWith,
  switchMap,
} from 'rxjs';
import { ApiService, mediaUrl, thumbnailUrl } from '../core/api.service';
import { EditService } from '../core/edit.service';
import { chosenFile, droppedFile, imageTypes, notAnImageMessage, pastedFile, shownFileName } from '../core/files';
import { PersonPhotoView, PhotoChoice, PhotoChoiceKind, PhotoChoicesResult, PhotoFrameView, SearchHit } from '../core/models';
import { readPreference, writePreference } from '../core/preferences';
import { EditDialog, trackChanges } from '../edit/dialog-changes';
import { confirmRemovalIn } from '../edit/open-dialog';
import { SaveState } from '../edit/save-state';
import { PersonAvatar } from './person-avatar';
import { PhotoFramer } from './photo-framer';
import { PhotoImaging } from './photo-imaging';
import { Confirmations } from '../edit/confirm-dialog';
import { HlmEmptyImports } from '@spartan-ng/helm/empty';

export interface PhotoDialogContext {
  personId: string;
  personName: string;
  /** Whether the person is known to be dead; only then is a new source titled for them. */
  deceased: boolean;
  photo: PersonPhotoView | null;
}

/** What the person's photo is to be taken from: a source file (`file`) or a citation image (`citation_image`), and the frame to start from when it is the saved one. */
interface ChosenPhoto {
  kind: PhotoChoiceKind;
  id: string;
  /** The saved frame, when the original was picked with Adjust framing. */
  frame: PhotoFrameView | null;
}

/** The most a photo's original may weigh, 50 MiB. */
const maxOriginalBytes = 52_428_800;

/** Where this browser keeps the source an original was last saved to. */
const lastSourceKey = 'kapwa.photo.lastSourceId';

/** A source an original can be saved to. */
interface SourceTarget {
  id: string;
  title: string;
}

/** A source that holds photos already, with how many. */
interface PhotoSource extends SourceTarget {
  photos: number;
}

type Choices =
  { status: 'loading' } | { status: 'failed' } | { status: 'ready'; result: PhotoChoicesResult };

/** Chooses, frames and removes a person's photo. Closes with `true` once the server has changed it. */
@Component({
  selector: 'app-photo-dialog',
  imports: [HlmEmptyImports, HlmAlertImports, HlmButton, HlmDialogImports, HlmFieldImports, HlmInput, HlmInputGroupImports, NgIcon, PersonAvatar, PhotoFramer],
  providers: [provideIcons({ lucideFileImage, lucideSearch })],
  host: { class: 'grid gap-6', '(document:paste)': 'onPaste($event)' },
  template: `
    <hlm-dialog-header>
      <h2 hlmDialogTitle>Photo</h2>
    </hlm-dialog-header>
    @if (framing()) {
      <app-photo-framer
        [source]="framedSource()!"
        [start]="chosen()?.frame ?? null"
        (dragover)="$event.preventDefault()"
        (drop)="onFramerDrop($event)"
      >
        @if (savedOn(); as title) {
          <p data-saved-on class="text-sm">{{ 'Already saved on ' + title }}</p>
        } @else if (taken()) {
          <div data-source-line class="grid gap-2 text-sm">
            @if (target(); as chosenSource) {
              <p>
                {{ 'The original is saved to ' + chosenSource.title }}
                <button hlmBtn type="button" variant="link" size="sm" class="h-auto p-0" (click)="target.set(null)">
                  Use a new source
                </button>
              </p>
            } @else {
              <hlm-field>
                <label hlmFieldLabel for="photo-new-source-title">The original is saved to the new source</label>
                <input
                  hlmInput
                  id="photo-new-source-title"
                  aria-label="Source title"
                  autocomplete="off"
                  [value]="newTitle()"
                  (input)="typeTitle($event)"
                />
                @if (titleExists()) {
                  <hlm-field-description>A source with this title exists</hlm-field-description>
                }
              </hlm-field>
              <div class="flex flex-wrap items-center gap-x-3">
                @if (suggestions().add; as add) {
                  <button hlmBtn type="button" variant="link" size="sm" class="h-auto p-0" (click)="target.set(add)">
                    {{ 'or add to ' + add.title + ' (has ' + add.photos + ' photos)' }}
                  </button>
                }
                @if (suggestions().last; as last) {
                  <button hlmBtn type="button" variant="link" size="sm" class="h-auto p-0" (click)="target.set(last)">
                    {{ 'or use ' + last.title + ' (used last)' }}
                  </button>
                }
              </div>
            }
          </div>
        }
      </app-photo-framer>
      @if (refusal(); as text) {
        <div hlmAlert variant="destructive"><p hlmAlertDescription>{{ text }}</p></div>
      }
    } @else {
      @if (context.photo; as photo) {
        <div class="flex items-center gap-4">
          <app-person-avatar [personId]="context.personId" [photoKey]="photo.key" [name]="context.personName" size="xl" [alt]="'Photo of ' + context.personName" />
          <div class="flex flex-wrap items-center gap-2">
            @if (photo.originalRemoved) {
              <span class="text-muted-foreground text-sm">Original removed</span>
            } @else {
              <button
                hlmBtn
                type="button"
                variant="outline"
                size="sm"
                [disabled]="busy()"
                (click)="adjust(photo)"
              >
                Adjust framing
              </button>
            }
            <button
              hlmBtn
              type="button"
              variant="outline"
              size="sm"
              [disabled]="busy()"
              (click)="remove()"
            >
              Remove photo
            </button>
          </div>
        </div>
      }
      <hlm-empty
        data-drop-area
        class="border p-4"
        (dragover)="$event.preventDefault()"
        (drop)="onDrop($event)"
      >
        <input
          #picker
          class="hidden"
          type="file"
          [accept]="accept"
          aria-label="Image file"
          (change)="onPick($event)"
        />
        <p hlmEmptyDescription>Drop an image here, or paste one from the clipboard.</p>
        <hlm-empty-content>
          <button hlmBtn type="button" variant="outline" size="sm" (click)="picker.click()">Choose a file</button>
        </hlm-empty-content>
      </hlm-empty>
      @if (refusal(); as text) {
        <div hlmAlert variant="destructive"><p hlmAlertDescription>{{ text }}</p></div>
      }
      <div class="grid gap-3">
        <hlm-input-group>
          <input
            hlmInputGroupInput
            type="search"
            aria-label="Search images"
            placeholder="Search images by name or source"
            autocomplete="off"
            (input)="search($event)"
          />
          <hlm-input-group-addon>
            <ng-icon name="lucideSearch" aria-hidden="true" />
          </hlm-input-group-addon>
        </hlm-input-group>
        @let found = choices();
        @switch (found.status) {
          @case ('failed') {
            <div hlmAlert variant="destructive"><p hlmAlertDescription>Could not load the images. Try again.</p></div>
          }
          @case ('ready') {
            @if (found.result.choices.length === 0) {
              <p class="text-muted-foreground text-sm">No images match.</p>
            } @else {
              <ul class="grid grid-cols-3 gap-3 sm:grid-cols-4">
                @for (item of found.result.choices; track item.kind + item.id) {
                  <li class="min-w-0">
                    <button
                      type="button"
                      data-photo-tile
                      class="hover:bg-muted focus-visible:ring-ring/50 grid w-full min-w-0 gap-1 rounded-md p-1 text-left transition-colors outline-none focus-visible:ring-[3px]"
                      (click)="pick(item)"
                    >
                      @if (failedThumbnails().includes(item.id)) {
                        <span class="bg-muted text-muted-foreground flex aspect-square w-full items-center justify-center rounded">
                          <ng-icon name="lucideFileImage" size="24" />
                        </span>
                      } @else {
                        <img
                          class="aspect-square w-full rounded object-cover"
                          loading="lazy"
                          alt=""
                          [src]="thumbnailUrl(item.id)"
                          (error)="thumbnailFailed(item.id)"
                        />
                      }
                      <span data-tile-title class="truncate text-sm">{{ title(item) }}</span>
                      <span data-tile-source class="text-muted-foreground truncate text-xs">{{
                        item.untrusted.sourceTitle
                      }}</span>
                    </button>
                  </li>
                }
              </ul>
              @if (found.result.truncated) {
                <p class="text-muted-foreground text-sm">
                  There are more images than shown. Search to find the others.
                </p>
              }
            }
          }
        }
      </div>
    }
    @if (write.message(); as text) {
      <div hlmAlert variant="destructive"><p hlmAlertDescription>{{ text }}</p></div>
    }
    <hlm-dialog-footer>
      @if (framing()) {
        <button hlmBtn type="button" variant="outline" [disabled]="busy()" (click)="back()">
          Back
        </button>
      }
      <button hlmBtn type="button" variant="outline" [disabled]="busy()" (click)="ref.close(undefined)">Cancel</button>
      @if (framing()) {
        <button
          hlmBtn
          type="button"
          [disabled]="!framer()?.ready() || busy() || missingTitle()"
          (click)="save()"
        >
          {{ write.saving() ? 'Saving…' : 'Save photo' }}
        </button>
      }
    </hlm-dialog-footer>
  `,
})
export class PhotoDialog implements EditDialog {
  private readonly api = inject(ApiService);
  private readonly edits = inject(EditService);
  private readonly confirmations = inject(Confirmations);
  protected readonly ref = inject<BrnDialogRef<boolean>>(BrnDialogRef);
  protected readonly context = injectBrnDialogContext<PhotoDialogContext>();

  protected readonly write = new SaveState();
  /** Whether Save has been pressed and the crop that comes before the write is still being made. */
  private readonly preparing = signal(false);
  /** Whether the photo is being saved, from the press of Save: nothing may change or close the dialog meanwhile. */
  protected readonly busy = computed(() => this.preparing() || this.write.saving());
  /** A picked original counts once it is picked anew or its frame is moved, so Adjust framing alone is no change. */
  readonly changes = trackChanges(() => {
    const file = this.taken();
    if (file) {
      const source = this.target()?.id ?? null;
      return { file: [file.name, file.size, file.lastModified], source, title: this.newTitle() };
    }
    const picked = this.chosen();
    return picked && (picked.frame === null || this.framer()?.moved()) ? [picked.kind, picked.id] : null;
  }, this.busy);
  private readonly imaging = inject(PhotoImaging);
  protected readonly thumbnailUrl = thumbnailUrl;
  /** The choices whose thumbnail did not load, shown by an icon instead. */
  protected readonly failedThumbnails = signal<string[]>([]);

  protected thumbnailFailed(id: string): void {
    this.failedThumbnails.update((ids) => [...ids, id]);
  }
  protected readonly accept = imageTypes.join(',');

  /** What the photo is to be taken from, once one is picked; the framing step reads it. */
  protected readonly chosen = signal<ChosenPhoto | null>(null);
  /** A file taken from this computer, framed in place of a tile. */
  protected readonly taken = signal<File | null>(null);
  /** The title of the source that already holds the taken file's bytes, once it is framed as that file. */
  protected readonly savedOn = signal<string | null>(null);
  /** Why the last file was refused, or null. */
  protected readonly refusal = signal<string | null>(null);
  /** The title for a new source holding the taken file. */
  protected readonly newTitle = signal('');
  /** The existing source the taken file goes to, or null for a new one. */
  protected readonly target = signal<SourceTarget | null>(null);
  protected readonly suggestions = signal<{ add: PhotoSource | null; last: SourceTarget | null }>({ add: null, last: null });
  private readonly checked = signal<{ title: string; exists: boolean } | null>(null);
  private readonly framer = viewChild(PhotoFramer);
  private generation = 0;

  protected readonly framing = computed(() => this.chosen() !== null || this.taken() !== null);
  protected readonly framedSource = computed<Blob | string | null>(() => {
    const file = this.taken();
    if (file) {
      return file;
    }
    const picked = this.chosen();
    return picked ? mediaUrl(picked.id) : null;
  });
  /** Whether a new source is to be made without a title to give it. */
  protected readonly missingTitle = computed(
    () => this.taken() !== null && this.target() === null && this.newTitle().trim() === '',
  );
  /** Whether the title in the field names an existing source. */
  protected readonly titleExists = computed(() => {
    const checked = this.checked();
    const typed = this.newTitle().trim();
    return checked !== null && checked.exists && checked.title === typed;
  });

  /** The title a new source starts with, or null to leave it blank: a title naming a living person can give them away. */
  private get defaultTitle(): string | null {
    return this.context.deceased ? `Photo of ${this.context.personName}` : null;
  }

  private readonly typedTitle = new BehaviorSubject('');
  private readonly checkTitles = this.typedTitle
    .pipe(
      map((text) => text.trim()),
      debounceTime(250),
      switchMap((text) =>
        text === '' ? of(null) : this.exact(text).pipe(
          map((hits) => ({ title: text, exists: hits.length > 0 })),
          catchError(() => of(null)),
        ),
      ),
    )
    .subscribe((result) => this.checked.set(result));

  constructor() {
    inject(DestroyRef).onDestroy(() => {
      this.generation++;
      this.checkTitles.unsubscribe();
    });
  }

  private readonly typed = new BehaviorSubject('');
  protected readonly choices = toSignal(
    merge(
      of(''),
      this.typed.pipe(
        map((text) => text.trim()),
        debounceTime(250),
        distinctUntilChanged(),
      ),
    ).pipe(
      distinctUntilChanged(),
      switchMap((q) => this.load(q)),
    ),
    { initialValue: { status: 'loading' } as Choices },
  );

  protected search(event: Event): void {
    this.typed.next((event.target as HTMLInputElement).value);
  }

  private load(q: string): Observable<Choices> {
    return this.api.photoChoices(this.context.personId, { q }).pipe(
      map((result): Choices => ({ status: 'ready', result })),
      catchError(() => of<Choices>({ status: 'failed' })),
      startWith<Choices>({ status: 'loading' }),
    );
  }

  protected title(item: PhotoChoice): string {
    return shownFileName(item.untrusted.name);
  }

  protected pick(item: PhotoChoice): void {
    // A file still being taken must not replace what the user picks meanwhile.
    this.generation++;
    this.refusal.set(null);
    this.taken.set(null);
    this.savedOn.set(null);
    this.chosen.set({ kind: item.kind, id: item.id, frame: null });
  }

  /** Picks the photo's original, to frame again from the saved position. */
  protected adjust(photo: PersonPhotoView): void {
    const id = photo.fromMediaId ?? photo.fromCitationImageId;
    if (id === null) {
      return;
    }
    this.generation++;
    this.refusal.set(null);
    this.chosen.set({ kind: photo.fromMediaId !== null ? 'file' : 'citation_image', id, frame: photo.frame });
  }

  protected back(): void {
    this.generation++;
    this.refusal.set(null);
    this.write.message.set(null);
    this.chosen.set(null);
    this.taken.set(null);
    this.savedOn.set(null);
  }

  protected onPick(event: Event): void {
    void this.take(chosenFile(event));
  }

  protected onDrop(event: Event): void {
    void this.take(droppedFile(event));
  }

  /**
   * A file dropped anywhere on the framer, the title field included, replaces the one being framed; text dropped on
   * the title field goes into it.
   */
  protected onFramerDrop(event: Event): void {
    if (event.target instanceof HTMLInputElement && !(event as DragEvent).dataTransfer?.files?.length) {
      return;
    }
    void this.take(droppedFile(event));
  }

  protected onPaste(event: ClipboardEvent): void {
    void this.take(pastedFile(event));
  }

  protected typeTitle(event: Event): void {
    const text = (event.target as HTMLInputElement).value;
    this.newTitle.set(text);
    this.typedTitle.next(text);
  }

  /**
   * Takes a file from this computer: refuses what is too large or not an image; frames as that file the one choice whose
   * bytes Kapwa already holds; otherwise frames the file and works out where its original may be saved.
   */
  private async take(file: File | null): Promise<void> {
    if (!file || this.busy()) {
      return;
    }
    if (!imageTypes.includes(file.type)) {
      this.refusal.set(notAnImageMessage);
      return;
    }
    if (file.size > maxOriginalBytes) {
      this.refusal.set('Use an image of at most 50 MiB.');
      return;
    }
    this.refusal.set(null);
    this.write.message.set(null);
    const run = ++this.generation;
    const hash = await this.imaging.hash(file).catch(() => null);
    if (run !== this.generation) {
      return;
    }
    if (hash !== null) {
      try {
        const found = await firstValueFrom(this.api.photoChoices(this.context.personId, { sha256: hash }));
        if (run !== this.generation) {
          return;
        }
        const held = found.choices[0];
        if (held) {
          this.pick(held);
          this.savedOn.set(held.untrusted.sourceTitle);
          return;
        }
      } catch {
        // Without the check the server's own duplicate rule still holds.
      }
    }
    this.chosen.set(null);
    this.savedOn.set(null);
    this.target.set(null);
    this.suggestions.set({ add: null, last: null });
    this.newTitle.set(this.defaultTitle ?? '');
    this.checked.set(null);
    this.taken.set(file);
    await this.suggest(run);
  }

  /** The sources whose title is exactly the text. */
  private exact(text: string): Observable<SearchHit[]> {
    return this.api
      .search(text, 'source')
      .pipe(map((found) => found.results.filter((hit) => hit.untrusted.nameAsWritten === text)));
  }

  /** Offers the source with the default title, when there is one, with its photo count, and the source used last. */
  private async suggest(run: number): Promise<void> {
    let add: PhotoSource | null = null;
    let matched: boolean | null = null;
    const title = this.defaultTitle;
    if (title !== null) {
      try {
        const match = (await firstValueFrom(this.exact(title)))[0];
        matched = match !== undefined;
        if (match) {
          const page = await firstValueFrom(this.api.source(match.id));
          const photos = page.files.filter((file) => imageTypes.includes(file.contentType)).length;
          add = { id: match.id, title, photos };
        }
      } catch {
        // The suggestion is only a convenience.
      }
    }
    if (run !== this.generation) {
      return;
    }
    this.suggestions.update((current) => ({ ...current, add }));
    // The default title is checked by the same search, unless the user has typed since.
    if (this.checked() === null && title !== null && matched !== null) {
      this.checked.set({ title, exists: matched });
    }
    const lastId = readPreference(lastSourceKey);
    if (lastId === null || lastId === add?.id) {
      return;
    }
    try {
      const page = await firstValueFrom(this.api.source(lastId));
      if (run === this.generation) {
        this.suggestions.update((current) => ({ ...current, last: { id: lastId, title: page.untrusted.title } }));
      }
    } catch {
      // The source is gone, so it is not offered.
    }
  }

  /** Crops the frame to a JPEG and saves it, taken from what was chosen; closes the dialog with `true`. */
  protected async save(): Promise<void> {
    const picked = this.chosen();
    const file = this.taken();
    const framer = this.framer();
    if ((!picked && !file) || !framer || this.busy()) {
      return;
    }
    this.preparing.set(true);
    let framed;
    try {
      framed = await framer.result();
    } catch {
      this.preparing.set(false);
      this.write.message.set('Could not prepare the photo. Try again.');
      return;
    }
    const target = this.target();
    const from = file
      ? target
        ? { original: file, sourceId: target.id }
        : { original: file, sourceTitle: this.newTitle().trim() }
      : picked!.kind === 'file'
        ? { mediaId: picked!.id }
        : { citationImageId: picked!.id };
    this.write.run(this.edits.savePhoto(this.context.personId, framed.photo, framed.frame, from), (saved) => {
      if (saved.sourceId !== null) {
        writePreference(lastSourceKey, saved.sourceId);
      }
      this.ref.close(true);
    });
    // The write has begun, so `write.saving` holds the dialog from here, and lets it go if the server refuses.
    this.preparing.set(false);
  }

  protected remove(): void {
    confirmRemovalIn(
      this.confirmations,
      this.ref,
      this.write,
      { title: 'Remove photo', text: "Remove this person's photo?", confirmLabel: 'Remove photo' },
      () => this.edits.removePhoto(this.context.personId),
    );
  }
}
