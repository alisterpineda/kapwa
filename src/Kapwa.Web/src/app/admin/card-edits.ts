import { Signal, WritableSignal, computed, linkedSignal, signal } from '@angular/core';
import { Observable } from 'rxjs';
import { writeMessage } from '../core/edit.service';

/** What is being edited in one settings card that saves as one, beside the values as they were last saved. */
export class CardEdits<T> {
  /** The values the server last sent or was sent, not the edits since. */
  readonly saved: WritableSignal<T>;
  /** The values as the card's fields hold them. */
  readonly draft: WritableSignal<T>;
  /** What Save sends: the draft without what the server would leave out, such as spaces around a text. */
  readonly entered: Signal<T>;
  readonly dirty: Signal<boolean>;
  /** Why the last save was refused, or null. */
  readonly message = signal<string | null>(null);
  /** Shows a brief Saved indicator right after a save. */
  readonly justSaved = signal(false);

  /** `loaded` reads the values from what the page loaded, and `tidy` makes of a draft what is sent. */
  constructor(loaded: () => T, tidy: (draft: T) => T) {
    this.saved = linkedSignal(loaded);
    this.draft = linkedSignal(loaded);
    this.entered = computed(() => tidy(this.draft()));
    this.dirty = computed(() => JSON.stringify(this.entered()) !== JSON.stringify(this.saved()));
  }

  discard(): void {
    this.clearOutcome();
    this.draft.set(this.saved());
  }

  /** Sends what was entered, and once it is saved hands `then` the answer with what was sent. Does nothing with no edits. */
  save<Answer>(send: (entered: T) => Observable<Answer>, then: (answer: Answer, sent: T) => void): void {
    if (!this.dirty()) {
      return;
    }
    this.clearOutcome();
    const typed = this.draft();
    const sent = this.entered();
    send(sent).subscribe({
      next: (answer) => {
        // What was typed while the save was sent stays. Discard then brought back the values saved before, which is no edit.
        if (this.draft() === typed || !this.dirty()) {
          this.draft.set(sent);
        }
        this.saved.set(sent);
        this.justSaved.set(true);
        then(answer, sent);
      },
      error: (error: unknown) => this.message.set(writeMessage(error)),
    });
  }

  private clearOutcome(): void {
    this.message.set(null);
    this.justSaved.set(false);
  }
}
