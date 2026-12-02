import { Component, computed, input, OnDestroy, signal } from '@angular/core';

const copiedForMs = 2000;

/** The record types a page can reference, named as the server names them. */
export type RecordType = 'person' | 'person_name' | 'fact' | 'relationship' | 'citation' | 'record_person' | 'claim';

/** A record's type and ID in one copyable line, to paste into the modelling-error log. */
@Component({
  selector: 'app-record-ref',
  template: `
    <span class="record-ref">
      <code>{{ text() }}</code>
      <button type="button" (click)="copy()">{{ copied() ? 'Copied' : 'Copy' }}</button>
    </span>
  `,
})
export class RecordRef implements OnDestroy {
  readonly recordType = input.required<RecordType>();
  readonly recordId = input.required<string>();

  protected readonly text = computed(() => `${this.recordType()} ${this.recordId()}`);
  protected readonly copied = signal(false);
  private timer: ReturnType<typeof setTimeout> | undefined;

  protected async copy(): Promise<void> {
    await navigator.clipboard.writeText(this.text());
    this.copied.set(true);
    clearTimeout(this.timer);
    this.timer = setTimeout(() => this.copied.set(false), copiedForMs);
  }

  ngOnDestroy(): void {
    clearTimeout(this.timer);
  }
}
