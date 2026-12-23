import { Component, computed, input } from '@angular/core';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideUser } from '@ng-icons/lucide';
import { HlmAvatarImports } from '@spartan-ng/helm/avatar';
import { HlmBadge } from '@spartan-ng/helm/badge';
import { HlmCard } from '@spartan-ng/helm/card';
import { HlmSeparator } from '@spartan-ng/helm/separator';
import { AudienceSettingsView } from '../core/models';

/** Compact live sample of how one living person appears under the current audience settings. */
@Component({
  selector: 'app-audience-preview',
  imports: [NgIcon, HlmAvatarImports, HlmBadge, HlmCard, HlmSeparator],
  providers: [provideIcons({ lucideUser })],
  template: `
    <div class="space-y-3 lg:sticky lg:top-6">
      <span class="text-muted-foreground block text-xs font-medium">Preview</span>

      @let visible = value().level === 'visible';

      <div hlmCard class="gap-0 py-0">
        <div class="flex items-center gap-3 p-3.5">
          <span hlmAvatar size="lg" aria-hidden="true">
            <span hlmAvatarFallback>
              @if (visible) {
                ER
              } @else {
                <ng-icon name="lucideUser" />
              }
            </span>
          </span>
          <div class="min-w-0">
            <div class="flex items-center gap-1.5">
              <span class="truncate text-sm font-medium">{{ sampleName() }}</span>
              <span hlmBadge variant="secondary">Living</span>
            </div>
            <p class="text-muted-foreground text-xs">
              {{ visible ? 'b. 1988 · Cebu City' : 'Facts hidden' }}
            </p>
          </div>
        </div>

        <hlm-separator />

        <dl class="space-y-2 p-3.5 text-xs">
          <div class="flex items-center justify-between gap-2">
            <dt class="text-muted-foreground">Sex and family ties</dt>
            <dd>Shown</dd>
          </div>
          <div class="flex items-center justify-between gap-2">
            <dt class="text-muted-foreground">Notes</dt>
            <dd [class]="visible ? '' : 'text-muted-foreground'">{{ visible ? 'Shown' : 'Hidden' }}</dd>
          </div>
          <div class="flex items-center justify-between gap-2">
            <dt class="text-muted-foreground">External IDs</dt>
            <dd [class]="visible ? '' : 'text-muted-foreground'">{{ visible ? 'Shown' : 'Hidden' }}</dd>
          </div>
          <div class="flex items-center justify-between gap-2">
            <dt class="text-muted-foreground">Citations on their page</dt>
            <dd [class]="visible ? '' : 'text-muted-foreground'">{{ visible ? 'Shown' : 'Hidden' }}</dd>
          </div>
          <div class="flex items-center justify-between gap-2">
            <dt class="text-muted-foreground">Source files</dt>
            <dd [class]="value().sourceFiles ? '' : 'text-muted-foreground'">
              {{ value().sourceFiles ? 'Shown' : 'Hidden' }}
            </dd>
          </div>
        </dl>
      </div>
    </div>
  `,
})
export class AudiencePreview {
  readonly value = input.required<AudienceSettingsView>();

  /** A sample living person, Elena Reyes, as the level names them. */
  protected readonly sampleName = computed(() => (this.value().level === 'visible' ? 'Elena Reyes' : 'Living Reyes'));
}
