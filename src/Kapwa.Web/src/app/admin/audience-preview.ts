import { Component, computed, input } from '@angular/core';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideEyeOff, lucideUser } from '@ng-icons/lucide';
import { HlmBadge } from '@spartan-ng/helm/badge';
import { HlmSeparator } from '@spartan-ng/helm/separator';
import { AudienceSettingsView } from '../core/models';
import { sampleLivingName } from './audience-terms';

/** Compact live sample of how one living person appears under the current audience settings. */
@Component({
  selector: 'app-audience-preview',
  imports: [NgIcon, HlmBadge, HlmSeparator],
  providers: [provideIcons({ lucideEyeOff, lucideUser })],
  template: `
    <div class="space-y-3 lg:sticky lg:top-6">
      <span class="text-muted-foreground block text-xs font-medium">Preview</span>

      @if (value().level === 'hidden') {
        <div class="border-border bg-card flex flex-col items-center gap-2 rounded-lg border border-dashed px-4 py-8 text-center">
          <ng-icon name="lucideEyeOff" class="text-muted-foreground text-lg" aria-hidden="true" />
          <p class="text-sm font-medium">Hidden</p>
          <p class="text-muted-foreground text-xs">Living people are omitted from the tree.</p>
        </div>
      } @else {
        @let visible = value().level === 'visible';
        @let showPhoto = visible || value().photo;
        @let showFacts = visible || value().facts;
        @let showRelationships = visible || value().relationships;
        @let showNotes = visible || value().notes;
        @let showExternalIds = visible || value().externalIds;
        @let showCitations = visible || value().citationsInFull;

        <div class="border-border bg-card rounded-lg border">
          <div class="flex items-center gap-3 p-3.5">
            <div
              class="flex size-9 shrink-0 items-center justify-center rounded-full border text-xs font-semibold"
              [class]="showPhoto ? 'bg-primary/10 text-primary border-primary/20' : 'bg-muted text-muted-foreground'"
              aria-hidden="true"
            >
              @if (showPhoto) {
                ER
              } @else {
                <ng-icon name="lucideUser" class="text-base" />
              }
            </div>
            <div class="min-w-0">
              <div class="flex items-center gap-1.5">
                <span class="truncate text-sm font-medium">{{ sampleName() }}</span>
                <span hlmBadge variant="secondary">Living</span>
              </div>
              <p class="text-muted-foreground text-xs">
                {{ showFacts ? 'b. 1988 · Cebu City' : 'Facts hidden' }}
              </p>
            </div>
          </div>

          <hlm-separator />

          <dl class="space-y-2 p-3.5 text-xs">
            <div class="flex items-center justify-between gap-2">
              <dt class="text-muted-foreground">Relationships</dt>
              <dd [class]="showRelationships ? '' : 'text-muted-foreground'">
                {{ showRelationships ? 'Shown' : 'Hidden' }}
              </dd>
            </div>
            <div class="flex items-center justify-between gap-2">
              <dt class="text-muted-foreground">Notes</dt>
              <dd [class]="showNotes ? '' : 'text-muted-foreground'">
                {{ showNotes ? 'Shown' : 'Hidden' }}
              </dd>
            </div>
            <div class="flex items-center justify-between gap-2">
              <dt class="text-muted-foreground">External IDs</dt>
              <dd [class]="showExternalIds ? '' : 'text-muted-foreground'">
                {{ showExternalIds ? 'Shown' : 'Hidden' }}
              </dd>
            </div>
            <div class="flex items-center justify-between gap-2">
              <dt class="text-muted-foreground">Citations</dt>
              <dd [class]="showCitations ? '' : 'text-muted-foreground'">
                {{ showCitations ? 'Full' : 'Redacted' }}
              </dd>
            </div>
            <div class="flex items-center justify-between gap-2">
              <dt class="text-muted-foreground">Source files</dt>
              <dd [class]="value().sourceFiles ? '' : 'text-muted-foreground'">
                {{ value().sourceFiles ? 'Shown' : 'Hidden' }}
              </dd>
            </div>
          </dl>
        </div>
      }
    </div>
  `,
})
export class AudiencePreview {
  readonly value = input.required<AudienceSettingsView>();

  protected readonly sampleName = computed(() => sampleLivingName(this.value()));
}
