import { Component, input, output } from '@angular/core';
import { HlmAlertImports } from '@spartan-ng/helm/alert';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmDialogImports } from '@spartan-ng/helm/dialog';
import { HlmFieldImports } from '@spartan-ng/helm/field';

/**
 * Shared chrome for edit dialogs: header with title (and optional description), form with `hlmFieldGroup`,
 * destructive refusal alert, and footer with optional left-aligned Delete button plus Cancel and Save.
 */
@Component({
  selector: 'app-edit-dialog-shell',
  imports: [HlmAlertImports, HlmButton, HlmDialogImports, HlmFieldImports],
  host: { class: 'grid gap-6' },
  template: `
    <hlm-dialog-header>
      <h2 hlmDialogTitle>{{ title() }}</h2>
      @if (description(); as text) {
        <p hlmDialogDescription>{{ text }}</p>
      }
      <ng-content select="[dialogDescription]" />
    </hlm-dialog-header>
    <form hlmFieldGroup novalidate (submit)="onSubmit($event)">
      <ng-content />
      @if (message(); as text) {
        <div hlmAlert variant="destructive"><p hlmAlertDescription>{{ text }}</p></div>
      }
      <hlm-dialog-footer>
        @if (deleteLabel(); as label) {
          <button hlmBtn type="button" variant="destructive" class="sm:mr-auto" [disabled]="saving()" (click)="deleted.emit()">
            {{ label }}
          </button>
        }
        <button hlmBtn type="button" variant="outline" [disabled]="saving()" (click)="cancelled.emit()">Cancel</button>
        <button hlmBtn type="submit" [disabled]="saving() || saveDisabled()">{{ saveLabel() }}</button>
      </hlm-dialog-footer>
    </form>
  `,
})
export class EditDialogShell {
  readonly title = input.required<string>();
  readonly description = input<string | null>(null);
  readonly message = input<string | null>(null);
  readonly saving = input(false);
  readonly saveLabel = input('Save');
  readonly saveDisabled = input(false);
  readonly deleteLabel = input<string | null>(null);

  readonly saved = output<Event>();
  readonly cancelled = output<void>();
  readonly deleted = output<void>();

  protected onSubmit(event: Event): void {
    event.preventDefault();
    this.saved.emit(event);
  }
}
