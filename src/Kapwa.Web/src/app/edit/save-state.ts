import { signal } from '@angular/core';
import { Observable } from 'rxjs';
import { writeMessage } from '../core/edit.service';

/**
 * One form's write: `saving` is true from the moment a write is sent, so its Save button can be disabled, and goes
 * back to false only when the write is refused, when `message` holds what to tell the user.
 */
export class SaveState {
  readonly saving = signal(false);
  readonly message = signal<string | null>(null);

  /** Sends the write unless one is still open, and calls `done` with its answer. */
  run<T>(request: Observable<T>, done: (value: T) => void): void {
    if (this.saving()) {
      return;
    }
    this.message.set(null);
    this.saving.set(true);
    request.subscribe({
      next: done,
      error: (error: unknown) => {
        this.message.set(writeMessage(error));
        this.saving.set(false);
      },
    });
  }
}

/** What a text box holds, or null when it is blank, since the server refuses an empty string for a date. */
export function textOrNull(text: string | null | undefined): string | null {
  const trimmed = text?.trim() ?? '';
  return trimmed === '' ? null : trimmed;
}

/** What a text box holds, or undefined when it is blank, so a request leaves the field out. */
export function blankToUndefined(text: string | null | undefined): string | undefined {
  return textOrNull(text) ?? undefined;
}
