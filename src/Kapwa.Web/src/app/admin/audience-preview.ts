import { Component, computed, input } from '@angular/core';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideUser } from '@ng-icons/lucide';
import { HlmAvatarImports } from '@spartan-ng/helm/avatar';
import { HlmBadge } from '@spartan-ng/helm/badge';
import { HlmCardImports } from '@spartan-ng/helm/card';
import { HlmSeparator } from '@spartan-ng/helm/separator';
import { AudienceSettingsView } from '../core/models';

/** Compact live sample of how one living person appears under the current audience settings. */
@Component({
  selector: 'app-audience-preview',
  imports: [NgIcon, HlmAvatarImports, HlmBadge, HlmCardImports, HlmSeparator],
  providers: [provideIcons({ lucideUser })],
  template: `
    <div class="space-y-3 lg:sticky lg:top-6">
      <span class="text-muted-foreground block text-xs font-medium">Preview</span>

      @let visible = value().level === 'visible';

      <div hlmCard size="sm">
        <div hlmCardHeader class="flex flex-row items-center gap-3">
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

        <div hlmCardContent>
          <dl class="space-y-2 text-xs">
            @for (row of rows(); track row.label) {
              <div class="flex items-center justify-between gap-2">
                <dt class="text-muted-foreground">{{ row.label }}</dt>
                <dd [class]="row.shown ? '' : 'text-muted-foreground'">{{ row.shown ? 'Shown' : 'Hidden' }}</dd>
              </div>
            }
          </dl>
        </div>
      </div>
    </div>
  `,
})
export class AudiencePreview {
  readonly value = input.required<AudienceSettingsView>();

  /** What of the sample person, and of the records about people, the audience is shown. */
  protected readonly rows = computed(() => {
    const { level, sourceFiles, memos } = this.value();
    const visible = level === 'visible';
    return [
      { label: 'Sex and family ties', shown: true },
      { label: 'Notes', shown: visible },
      { label: 'External IDs', shown: visible },
      { label: 'Citations on their page', shown: visible },
      { label: 'Source files', shown: sourceFiles },
      { label: 'Memos', shown: memos },
    ];
  });

  /** A sample living person, Elena Reyes, as the level names them. */
  protected readonly sampleName = computed(() => (this.value().level === 'visible' ? 'Elena Reyes' : 'Living Reyes'));
}
