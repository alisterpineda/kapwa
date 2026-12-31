import { Component, input, output } from '@angular/core';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmFieldImports } from '@spartan-ng/helm/field';

/**
 * Shared recessed surface for inline editors on the citation page (new facts and new relationships):
 * header bar with title + Remove button, projected fields, optional error message, and Done footer.
 */
@Component({
  selector: 'app-inline-editor-card',
  imports: [HlmButton, HlmFieldImports],
  host: { class: 'bg-muted/30 grid gap-3 rounded-md p-3 text-sm' },
  template: `
    <div class="flex items-center justify-between gap-2">
      <span class="font-medium">{{ title() }}</span>
      <button hlmBtn variant="ghost" size="sm" type="button" [attr.aria-label]="removeLabel()" (click)="removed.emit()">
        Remove
      </button>
    </div>

    <ng-content />

    @if (error(); as text) {
      <hlm-field-error forceShow>{{ text }}</hlm-field-error>
    }
    <div class="flex justify-end">
      <button hlmBtn variant="outline" size="sm" type="button" (click)="done.emit()">Done</button>
    </div>
  `,
})
export class InlineEditorCard {
  readonly title = input.required<string>();
  readonly removeLabel = input.required<string>();
  readonly error = input<string | null | undefined>(null);
  readonly removed = output<void>();
  readonly done = output<void>();
}
