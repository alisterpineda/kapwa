import { Component, computed, inject, linkedSignal, signal } from '@angular/core';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideCheck } from '@ng-icons/lucide';
import { map, of } from 'rxjs';
import { HlmAlert } from '@spartan-ng/helm/alert';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmCardImports } from '@spartan-ng/helm/card';
import { HlmFieldImports } from '@spartan-ng/helm/field';
import { HlmInput } from '@spartan-ng/helm/input';
import { ApiService } from '../core/api.service';
import { EditService, writeMessage } from '../core/edit.service';
import { LoadFailed } from '../core/load-failed';
import { AdminSystemView } from '../core/models';
import { Loaded, loadOn, readyValue } from '../core/route-load';
import { Site, defaultSiteName } from '../core/site';
import { HasUnsavedChanges } from '../core/unsaved-changes.guard';

/** The settings of the instance itself, which an admin sets: for now the site's name alone. */
@Component({
  imports: [NgIcon, HlmAlert, HlmButton, HlmCardImports, HlmFieldImports, HlmInput, LoadFailed],
  providers: [provideIcons({ lucideCheck })],
  host: {
    '(window:beforeunload)': 'onBeforeUnload($event)',
  },
  template: `
    <div class="max-w-4xl space-y-6 pb-8">
      <h1 class="text-2xl font-semibold tracking-tight">System</h1>

      @if (state(); as current) {
        @if (current.status === 'failed') {
          <app-load-failed />
        } @else if (current.status === 'ready') {
          <form hlmCard aria-labelledby="general-heading" (submit)="$event.preventDefault(); save()">
            <div hlmCardHeader>
              <h2 hlmCardTitle id="general-heading">General</h2>
            </div>

            <div hlmCardContent>
              <hlm-field>
                <label hlmFieldLabel for="site-name">Site name</label>
                <input
                  hlmInput
                  id="site-name"
                  type="text"
                  class="max-w-sm"
                  autocomplete="off"
                  [maxLength]="current.value.siteNameMax"
                  [placeholder]="current.value.defaultSiteName"
                  [value]="siteName()"
                  (input)="siteName.set($any($event.target).value)"
                />
                <hlm-field-description>
                  Shown in the sidebar, on the start page, in the browser tab and as the installed app's name. Leave it empty to show {{ current.value.defaultSiteName }}.
                </hlm-field-description>
              </hlm-field>
              @if (message(); as text) {
                <div hlmAlert variant="destructive" class="mt-4">{{ text }}</div>
              }
            </div>

            <div hlmCardFooter class="justify-between gap-3">
              <div class="flex items-center gap-2 text-xs">
                @if (dirty()) {
                  <span class="bg-primary inline-block size-1.5 rounded-full" aria-hidden="true"></span>
                  <span class="font-medium">Unsaved changes</span>
                } @else if (justSaved()) {
                  <ng-icon name="lucideCheck" class="text-sm" aria-hidden="true" />
                  <span class="font-medium">Saved</span>
                }
              </div>
              <div class="flex items-center gap-2">
                @if (dirty()) {
                  <button hlmBtn type="button" variant="outline" size="sm" (click)="discard()">Discard</button>
                }
                <button hlmBtn type="submit" size="sm" [disabled]="!dirty()">Save</button>
              </div>
            </div>
          </form>
        }
      }
    </div>
  `,
})
export class SystemPage implements HasUnsavedChanges {
  private readonly api = inject(ApiService);
  private readonly edit = inject(EditService);
  private readonly site = inject(Site);

  protected readonly state = loadOn<null, Loaded<AdminSystemView>>(
    of(null),
    () => this.api.adminSystem().pipe(map((value): Loaded<AdminSystemView> => ({ status: 'ready', value }))),
    () => ({ status: 'failed' }),
    { status: 'loading' },
  );
  private readonly loaded = readyValue(this.state);
  /** The site name the server last saved or sent, not the edits since; empty while it is unset. */
  protected readonly savedSiteName = linkedSignal(() => this.loaded()?.siteName ?? '');
  /** The site name field's text, as typed. */
  protected readonly siteName = linkedSignal(() => this.loaded()?.siteName ?? '');
  /** The name Save sends: the field's text without the spaces around it. Empty unsets the name. */
  private readonly entered = computed(() => this.siteName().trim());
  protected readonly dirty = computed(() => this.entered() !== this.savedSiteName());
  /** Why the last save was refused, or null. */
  protected readonly message = signal<string | null>(null);
  /** Shows a brief Saved indicator right after a save. */
  protected readonly justSaved = signal(false);

  /** Used by `unsavedChangesGuard` to warn before navigating away with unsaved edits. */
  hasUnsavedChanges(): boolean {
    return this.dirty();
  }

  protected onBeforeUnload(event: BeforeUnloadEvent): void {
    if (this.dirty()) {
      event.preventDefault();
    }
  }

  protected discard(): void {
    this.message.set(null);
    this.justSaved.set(false);
    this.siteName.set(this.savedSiteName());
  }

  protected save(): void {
    if (!this.dirty()) {
      return;
    }
    this.message.set(null);
    this.justSaved.set(false);
    const siteName = this.entered();
    this.edit.setSiteName(siteName || null).subscribe({
      next: () => {
        this.savedSiteName.set(siteName);
        this.siteName.set(siteName);
        this.site.name.set(siteName || (this.loaded()?.defaultSiteName ?? defaultSiteName));
        this.justSaved.set(true);
      },
      error: (error: unknown) => this.message.set(writeMessage(error)),
    });
  }
}
