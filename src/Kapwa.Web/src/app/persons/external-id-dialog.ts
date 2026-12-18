import { Component, computed, inject, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { FormControl, FormGroup, ReactiveFormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { BrnDialogRef, injectBrnDialogContext } from '@spartan-ng/brain/dialog';
import { Observable, catchError, map, of, switchMap, throwError } from 'rxjs';
import { HlmAlert } from '@spartan-ng/helm/alert';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmDialogImports } from '@spartan-ng/helm/dialog';
import { HlmFieldImports } from '@spartan-ng/helm/field';
import { HlmInput } from '@spartan-ng/helm/input';
import { HlmNativeSelectImports } from '@spartan-ng/helm/native-select';
import { ApiService } from '../core/api.service';
import { EditService } from '../core/edit.service';
import { label, unnamedPersonName } from '../core/labels';
import { ExternalIdView, NewExternalId } from '../core/models';
import { serverCode } from '../core/server-message';
import { externalIdSystems } from '../core/vocabulary';
import { SaveState } from '../edit/save-state';
import { externalIdProblem, suggestedExternalId } from './external-ids';

export interface ExternalIdContext {
  personId: string;
  /** The external ID to edit; left out when the dialog adds one. */
  externalId?: ExternalIdView;
}

/** Who already carries an external ID the user tried to save: this person, or another one the reader may open. */
type Holder = { self: true } | { self: false; id: string; name: string };

/**
 * Adds an external ID to a person, or edits one. A value that is not an ID as typed, such as a pasted link, gets a
 * suggestion the user can take, and is not sent: saving it says under the box what an ID looks like. An ID someone else
 * carries is refused by the server and named here. Closes with `true`
 * once the server has saved it.
 */
@Component({
  selector: 'app-external-id-dialog',
  imports: [ReactiveFormsModule, RouterLink, HlmAlert, HlmButton, HlmDialogImports, HlmFieldImports, HlmInput, HlmNativeSelectImports],
  host: { class: 'grid gap-6' },
  template: `
    <hlm-dialog-header>
      <h2 hlmDialogTitle>{{ context.externalId ? 'Edit external ID' : 'Add external ID' }}</h2>
    </hlm-dialog-header>
    <form hlmFieldGroup novalidate [formGroup]="form" (submit)="save($event)">
      <hlm-field>
        <label hlmFieldLabel for="external-id-system">System</label>
        <hlm-native-select selectId="external-id-system" formControlName="system">
          @for (system of systems; track system) {
            <option hlmNativeSelectOption [value]="system">{{ label(system) }}</option>
          }
        </hlm-native-select>
      </hlm-field>
      <hlm-field>
        <label hlmFieldLabel for="external-id-value">ID</label>
        <input hlmInput id="external-id-value" type="text" autocomplete="off" formControlName="value" [forceInvalid]="!!problem()" />
        @if (problem(); as text) {
          <hlm-field-error forceShow class="problem">{{ text }}</hlm-field-error>
        }
        @if (suggestion(); as id) {
          <p hlmFieldDescription class="suggestion">
            Did you mean
            <button hlmBtn type="button" variant="link" class="h-auto p-0" (click)="take(id)">{{ id }}</button>?
          </p>
        }
      </hlm-field>
      @if (holder(); as who) {
        <div hlmAlert variant="destructive" role="alert" class="holder">
          @if (who.self) {
            This person already has this ID.
          } @else {
            <p>
              {{ who.name }} already has this ID.
              <a class="underline underline-offset-4" [routerLink]="['/persons', who.id]" (click)="ref.close(undefined)">Open {{ who.name }}</a>
            </p>
          }
        </div>
      } @else if (message(); as text) {
        <div hlmAlert variant="destructive" role="alert">{{ text }}</div>
      }
      <hlm-dialog-footer>
        <button hlmBtn type="button" variant="outline" (click)="ref.close(undefined)">Cancel</button>
        <button hlmBtn type="submit" [disabled]="saving()">Save</button>
      </hlm-dialog-footer>
    </form>
  `,
})
export class ExternalIdDialog {
  private readonly edits = inject(EditService);
  private readonly api = inject(ApiService);
  protected readonly ref = inject<BrnDialogRef<boolean>>(BrnDialogRef);
  protected readonly context = injectBrnDialogContext<ExternalIdContext>();

  protected readonly label = label;
  protected readonly systems = externalIdSystems;

  protected readonly form = new FormGroup({
    system: new FormControl(this.context.externalId?.system ?? externalIdSystems[0], { nonNullable: true }),
    value: new FormControl(this.context.externalId?.untrusted.value ?? '', { nonNullable: true }),
  });

  private readonly typed = toSignal(this.form.valueChanges.pipe(map(() => this.form.getRawValue())), {
    initialValue: this.form.getRawValue(),
  });

  /** The ID the user most likely means, when what they typed is not one as it stands. */
  protected readonly suggestion = computed(() => suggestedExternalId(this.typed().system, this.typed().value));

  /** Whether the user has tried to save, after which what is wrong with the ID shows, and stays current as they type. */
  private readonly tried = signal(false);

  /** What is wrong with the ID as it stands, once the user has tried to save: blank, or not shaped as its system writes IDs. */
  protected readonly problem = computed(() => {
    if (!this.tried()) {
      return null;
    }
    const { system, value } = this.typed();
    return value.trim() === '' ? 'Enter the ID.' : externalIdProblem(system, value.trim());
  });
  protected readonly holder = signal<Holder | null>(null);

  private readonly write = new SaveState();
  protected readonly saving = this.write.saving;
  protected readonly message = this.write.message;

  protected take(id: string): void {
    this.form.controls.value.setValue(id);
  }

  protected save(event: Event): void {
    event.preventDefault();
    const { system, value } = this.form.getRawValue();
    const externalId: NewExternalId = { system, value: value.trim() };
    this.tried.set(true);
    if (this.problem()) {
      return;
    }
    this.holder.set(null);
    const id = this.context.externalId?.id;
    const request: Observable<unknown> = id
      ? this.edits.updateExternalId(id, externalId)
      : this.edits.addExternalId(this.context.personId, externalId);
    this.write.run(request.pipe(catchError((error: unknown) => this.nameHolder(error, externalId))), () => this.ref.close(true));
  }

  /** On a refusal because someone carries the ID, finds who before passing the refusal on; any other error passes as it is. */
  private nameHolder(error: unknown, externalId: NewExternalId): Observable<never> {
    if (serverCode(error) !== 'external_id_exists') {
      return throwError(() => error);
    }
    return this.api.personByExternalId(externalId.system, externalId.value).pipe(
      catchError(() => of(null)),
      switchMap((found) => {
        const hit = found?.results[0];
        if (hit) {
          this.holder.set(
            hit.id === this.context.personId
              ? { self: true }
              : { self: false, id: hit.id, name: hit.untrusted.nameAsWritten ?? unnamedPersonName },
          );
        }
        return throwError(() => error);
      }),
    );
  }
}
