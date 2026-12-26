import { Component, inject, signal } from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule } from '@angular/forms';
import { BrnDialogRef, injectBrnDialogContext } from '@spartan-ng/brain/dialog';
import { HlmAlert } from '@spartan-ng/helm/alert';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmDialogImports } from '@spartan-ng/helm/dialog';
import { HlmFieldImports } from '@spartan-ng/helm/field';
import { HlmInput } from '@spartan-ng/helm/input';
import { HlmToggleGroupImports } from '@spartan-ng/helm/toggle-group';
import { EditService } from '../core/edit.service';
import { SharedPasswordRole, SharedPasswordView } from '../core/models';
import { segmentedItem, segmentedTrack } from '../core/segmented';
import { roleLabels } from '../core/session.service';
import { Confirmations } from '../edit/confirm-dialog';
import { EditDialog, trackChanges } from '../edit/dialog-changes';
import { askToConfirm } from '../edit/open-dialog';
import { SaveState } from '../edit/save-state';
import { suggestPassword } from './suggested-password';

export interface SharedPasswordContext {
  /** Absent for a shared password that does not exist yet. */
  entry?: SharedPasswordView;
}

/** The fewest characters the server takes in a password, spaces around it not counted. */
const passwordMinLength = 12;

/**
 * Edits a shared password, or adds one with a suggested password, and closes with `true` once the server has saved it.
 * Letting one read as a viewer that did not before is confirmed first.
 */
@Component({
  selector: 'app-shared-password-dialog',
  imports: [ReactiveFormsModule, HlmAlert, HlmButton, HlmDialogImports, HlmFieldImports, HlmInput, HlmToggleGroupImports],
  host: { class: 'grid gap-6' },
  template: `
    <hlm-dialog-header>
      <h2 hlmDialogTitle>{{ context.entry ? 'Edit shared password' : 'Add shared password' }}</h2>
    </hlm-dialog-header>
    <form hlmFieldGroup novalidate [formGroup]="form" (submit)="save($event)">
      <hlm-field>
        <label hlmFieldLabel for="shared-password-name">Name</label>
        <input hlmInput id="shared-password-name" type="text" autocomplete="off" formControlName="name" [forceInvalid]="blankName()" />
        <hlm-field-description>Only admins see this.</hlm-field-description>
        @if (blankName()) {
          <hlm-field-error forceShow>Enter a name.</hlm-field-error>
        }
      </hlm-field>
      <hlm-field>
        <label hlmFieldLabel for="shared-password-password">Password</label>
        <div class="flex gap-2">
          <input
            hlmInput
            id="shared-password-password"
            type="text"
            class="min-w-0 flex-1"
            autocomplete="off"
            autocapitalize="off"
            autocorrect="off"
            spellcheck="false"
            formControlName="password"
            [forceInvalid]="shortPassword()"
          />
          <button hlmBtn type="button" variant="outline" [disabled]="saving()" (click)="suggest()">Suggest</button>
        </div>
        <hlm-field-description>
          At least 12 characters. Don't use one you use elsewhere.
          @if (context.entry) {
            Changing it signs out everyone who used the old one.
          }
        </hlm-field-description>
        @if (shortPassword()) {
          <hlm-field-error forceShow>Use at least 12 characters.</hlm-field-error>
        }
      </hlm-field>
      <hlm-field>
        <span hlmFieldLabel id="shared-password-role">Reads as</span>
        <hlm-toggle-group
          class="w-full max-w-xs"
          [class]="segmentedTrack"
          type="single"
          size="sm"
          spacing="0.5"
          [nullable]="false"
          formControlName="role"
          aria-labelledby="shared-password-role"
        >
          <button hlmToggleGroupItem class="flex-1" [class]="segmentedItem" type="button" value="guest">{{ roleLabels.guest }}</button>
          <button hlmToggleGroupItem class="flex-1" [class]="segmentedItem" type="button" value="viewer">{{ roleLabels.viewer }}</button>
        </hlm-toggle-group>
        <hlm-field-description>
          {{ form.controls.role.value === 'viewer' ? 'Everything, private records and living people included.' : 'What the Guests settings on this page allow.' }}
        </hlm-field-description>
      </hlm-field>
      @if (message(); as text) {
        <div hlmAlert variant="destructive" role="alert">{{ text }}</div>
      }
      <hlm-dialog-footer>
        <button hlmBtn type="button" variant="outline" [disabled]="saving()" (click)="ref.close(undefined)">Cancel</button>
        <button hlmBtn type="submit" [disabled]="saving()">{{ saveLabel }}</button>
      </hlm-dialog-footer>
    </form>
  `,
})
export class SharedPasswordDialog implements EditDialog {
  private readonly edits = inject(EditService);
  private readonly confirmations = inject(Confirmations);
  protected readonly ref = inject<BrnDialogRef<boolean>>(BrnDialogRef);
  protected readonly context = injectBrnDialogContext<SharedPasswordContext>();

  protected readonly roleLabels = roleLabels;
  protected readonly segmentedTrack = segmentedTrack;
  protected readonly segmentedItem = segmentedItem;
  protected readonly saveLabel = this.context.entry ? 'Save' : 'Add';

  protected readonly form = new FormGroup({
    name: new FormControl(this.context.entry?.name ?? '', { nonNullable: true }),
    password: new FormControl(this.context.entry?.password ?? suggestPassword(), { nonNullable: true }),
    role: new FormControl<SharedPasswordRole>(this.context.entry?.role ?? 'guest', { nonNullable: true }),
  });

  /** Whether Save was pressed while the name is blank. */
  protected readonly blankName = signal(false);
  /** Whether Save was pressed while the password is too short. */
  protected readonly shortPassword = signal(false);

  private readonly write = new SaveState();
  protected readonly saving = this.write.saving;
  protected readonly message = this.write.message;
  readonly changes = trackChanges(() => this.form.getRawValue(), this.write.saving);

  protected suggest(): void {
    this.form.controls.password.setValue(suggestPassword());
  }

  protected save(event: Event): void {
    event.preventDefault();
    const { role, ...typed } = this.form.getRawValue();
    const name = typed.name.trim();
    const password = typed.password.trim();
    this.blankName.set(name === '');
    this.shortPassword.set(password.length < passwordMinLength);
    if (this.blankName() || this.shortPassword()) {
      return;
    }
    const save = { name, password, role };
    const entry = this.context.entry;
    const send = () => {
      if (entry) {
        this.write.run(this.edits.updateSharedPassword(entry.id, save), () => this.ref.close(true));
      } else {
        this.write.run(this.edits.createSharedPassword(save), () => this.ref.close(true));
      }
    };
    if (role !== 'viewer' || entry?.role === 'viewer') {
      send();
      return;
    }
    this.write.message.set(null);
    askToConfirm(
      this.confirmations,
      {
        title: 'Let this password read everything?',
        text: 'Anyone with it will read private records, issues and living people in full, whatever the settings on this page are.',
        confirmLabel: this.saveLabel,
      },
      send,
    );
  }
}
