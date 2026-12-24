import { Component, Injectable, effect, inject, signal, untracked, viewChild } from '@angular/core';
import { HlmAlertDialog, HlmAlertDialogImports } from '@spartan-ng/helm/alert-dialog';
import { Observable } from 'rxjs';

export interface ConfirmContext {
  title: string;
  text: string;
  confirmLabel: string;
  /** What the button that answers no reads; "Cancel" when absent. */
  cancelLabel?: string;
}

/** A question waiting for the user's answer, and what to tell the one who asked it. */
export interface ConfirmRequest {
  readonly context: ConfirmContext;
  /** Tells the asker the answer, once; later calls do nothing. */
  answer(confirmed: boolean): void;
}

/**
 * Asks the user to confirm something that cannot be done in a click, in the one alert dialog the app's frame holds. One
 * question is asked at a time: a new one answers the one still open with no.
 */
@Injectable({ providedIn: 'root' })
export class Confirmations {
  private readonly current = signal<ConfirmRequest | null>(null);

  /** The question being asked, or null when none is. */
  readonly request = this.current.asReadonly();

  /** Asks when subscribed to, and emits once: true when the user confirms, false when they cancel or close it. */
  ask(context: ConfirmContext): Observable<boolean> {
    return new Observable<boolean>((subscriber) => {
      let answered = false;
      const request: ConfirmRequest = {
        context,
        answer: (confirmed) => {
          if (!answered) {
            answered = true;
            subscriber.next(confirmed);
            subscriber.complete();
          }
        },
      };
      this.current()?.answer(false);
      this.current.set(request);
      // Whoever asked has stopped listening, so the question is put away unanswered.
      return () => {
        answered = true;
        if (this.current() === request) {
          this.current.set(null);
        }
      };
    });
  }

  /** Puts the question away and tells the asker the answer, so an asker that asks again finds the dialog free. */
  settle(request: ConfirmRequest, confirmed: boolean): void {
    if (this.current() === request) {
      this.current.set(null);
    }
    request.answer(confirmed);
  }
}

/**
 * The alert dialog every confirmation is asked in, placed once in the app's frame. It opens when a question is asked
 * and answers it when it closes: yes from the confirm button, no from the cancel button or Escape. A click outside does not close it.
 */
@Component({
  selector: 'app-confirm-host',
  imports: [HlmAlertDialogImports],
  template: `
    <hlm-alert-dialog (closed)="closed($event)">
      <hlm-alert-dialog-content *hlmAlertDialogPortal="let ctx">
        @if (confirmations.request(); as request) {
          <hlm-alert-dialog-header>
            <h2 hlmAlertDialogTitle>{{ request.context.title }}</h2>
            <p hlmAlertDialogDescription>{{ request.context.text }}</p>
          </hlm-alert-dialog-header>
          <hlm-alert-dialog-footer>
            <button hlmAlertDialogCancel>{{ request.context.cancelLabel ?? 'Cancel' }}</button>
            <button hlmAlertDialogAction variant="destructive" (click)="ctx.close(true)">{{ request.context.confirmLabel }}</button>
          </hlm-alert-dialog-footer>
        }
      </hlm-alert-dialog-content>
    </hlm-alert-dialog>
  `,
})
export class ConfirmHost {
  protected readonly confirmations = inject(Confirmations);
  private readonly dialog = viewChild.required(HlmAlertDialog);
  /** The question the open dialog was opened for, which its closing answers. */
  private asked: ConfirmRequest | null = null;

  constructor() {
    effect(() => {
      const request = this.confirmations.request();
      untracked(() => {
        if (request) {
          this.asked = request;
          this.dialog().open();
        } else {
          this.dialog().close();
        }
      });
    });
  }

  protected closed(result: unknown): void {
    const asked = this.asked;
    this.asked = null;
    if (asked) {
      this.confirmations.settle(asked, result === true);
    }
  }
}
