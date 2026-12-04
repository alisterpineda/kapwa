import { Component, computed, ElementRef, inject, input, OnDestroy, signal, viewChild } from '@angular/core';
import { HlmButton } from '@spartan-ng/helm/button';

import { RecordIds } from './record-ids';

const copiedForMs = 2000;

/** The record types a page can reference, named as the server names them. */
export type RecordType = 'person' | 'person_name' | 'fact' | 'relationship' | 'citation' | 'citation_name';

/** A record's type and ID in one copyable line, to paste into the modelling-error log. Drawn only while record IDs are shown. */
@Component({
  selector: 'app-record-ref',
  imports: [HlmButton],
  template: `
    @if (ids.shown()) {
      <span class="inline-flex items-center gap-1 font-mono text-xs text-muted-foreground">
        <code #reference>{{ text() }}</code>
        <button hlmBtn variant="ghost" size="xs" type="button" (click)="copy()">{{ done() ?? 'Copy' }}</button>
      </span>
    }
  `,
})
export class RecordRef implements OnDestroy {
  protected readonly ids = inject(RecordIds);
  readonly recordType = input.required<RecordType>();
  readonly recordId = input.required<string>();

  protected readonly text = computed(() => `${this.recordType()} ${this.recordId()}`);
  protected readonly done = signal<'Copied' | 'Selected' | null>(null);
  private readonly reference = viewChild<ElementRef<HTMLElement>>('reference');
  private timer: ReturnType<typeof setTimeout> | undefined;

  /** Copies the reference, or leaves it selected to copy by hand when the browser has no clipboard or refuses. */
  protected async copy(): Promise<void> {
    let copied = false;
    try {
      // The clipboard is missing outside https and localhost.
      if (navigator.clipboard) {
        await navigator.clipboard.writeText(this.text());
        copied = true;
      }
    } catch {
      copied = false;
    }
    if (!copied) {
      const selection = window.getSelection();
      selection?.removeAllRanges();
      const reference = this.reference();
      if (reference) {
        selection?.selectAllChildren(reference.nativeElement);
      }
    }
    this.done.set(copied ? 'Copied' : 'Selected');
    clearTimeout(this.timer);
    this.timer = setTimeout(() => this.done.set(null), copiedForMs);
  }

  ngOnDestroy(): void {
    clearTimeout(this.timer);
  }
}
