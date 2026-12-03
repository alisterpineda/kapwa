import { Component, inject } from '@angular/core';
import { BrnDialogRef, injectBrnDialogContext } from '@spartan-ng/brain/dialog';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmDialogImports } from '@spartan-ng/helm/dialog';

export interface ConfirmContext {
  title: string;
  text: string;
  confirmLabel: string;
}

/** Asks the user to confirm something that cannot be done in a click. Closes with `true` when they confirm. */
@Component({
  selector: 'app-confirm-dialog',
  imports: [HlmButton, HlmDialogImports],
  host: { class: 'grid gap-6' },
  template: `
    <hlm-dialog-header>
      <h2 hlmDialogTitle>{{ context.title }}</h2>
      <p hlmDialogDescription>{{ context.text }}</p>
    </hlm-dialog-header>
    <hlm-dialog-footer>
      <button hlmBtn type="button" variant="outline" (click)="ref.close(undefined)">Cancel</button>
      <button hlmBtn type="button" variant="destructive" (click)="ref.close(true)">{{ context.confirmLabel }}</button>
    </hlm-dialog-footer>
  `,
})
export class ConfirmDialog {
  protected readonly context = injectBrnDialogContext<ConfirmContext>();
  protected readonly ref = inject<BrnDialogRef<boolean>>(BrnDialogRef);
}
