import { Component, computed, input, model } from '@angular/core';
import { RouterLink } from '@angular/router';
import { HlmFieldImports } from '@spartan-ng/helm/field';
import { HlmSwitchImports } from '@spartan-ng/helm/switch';
import { HlmToggleGroupImports } from '@spartan-ng/helm/toggle-group';
import { AudienceSettingsView } from '../core/models';
import { segmentedItem, segmentedTrack } from '../core/segmented';

type Level = AudienceSettingsView['level'];

const levels: { value: Level; label: string; hint: string }[] = [
  { value: 'visible', label: 'Visible', hint: 'Full profile and details.' },
  { value: 'masked', label: 'Masked', hint: "'Living' and their surname, with their sex and family ties." },
];

/** How living people show to one audience: in full or masked, and whether it reads source files and memos. */
@Component({
  selector: 'app-audience-fields',
  imports: [HlmFieldImports, HlmSwitchImports, HlmToggleGroupImports, RouterLink],
  template: `
    <section hlmFieldGroup [attr.aria-labelledby]="id('heading')">
      <h3 class="sr-only" [id]="id('heading')">{{ audience() }}</h3>

      <!-- Visibility level -->
      <hlm-field [attr.aria-labelledby]="id('level-label')">
        <span hlmFieldTitle [id]="id('level-label')">Visibility</span>
        <hlm-toggle-group
          class="w-full max-w-xs"
          [class]="segmentedTrack"
          type="single"
          size="sm"
          spacing="0.5"
          [nullable]="false"
          [value]="value().level"
          (valueChange)="changeLevel($any($event))"
        >
          @for (level of levels; track level.value) {
            <button
              hlmToggleGroupItem
              class="flex-1"
              [class]="segmentedItem"
              type="button"
              [id]="id('level-' + level.value)"
              [value]="level.value"
            >
              {{ level.label }}
            </button>
          }
        </hlm-toggle-group>
        <hlm-field-description>{{ levelHint() }}</hlm-field-description>
        @if (value().level === 'masked') {
          <hlm-field-description>
            {{ value().memos ? 'Citations and memos' : 'Citations' }} about living people show unless they are private. Check them in
            <a routerLink="/issues">Issues</a>{{ value().memos && !memosListed() ? ', which lists the memos once you save' : '' }}.
          </hlm-field-description>
        }
      </hlm-field>

      <!-- Source files -->
      <hlm-field orientation="horizontal" class="border-border border-t pt-5">
        <hlm-field-content>
          <label hlmFieldLabel class="cursor-pointer" [for]="id('source-files')">Source files</label>
          <hlm-field-description>Show uploaded scans and documents.</hlm-field-description>
        </hlm-field-content>
        <hlm-switch
          [inputId]="id('source-files')"
          [checked]="value().sourceFiles"
          (checkedChange)="change({ sourceFiles: $event })"
        />
      </hlm-field>

      <!-- Memos -->
      <hlm-field orientation="horizontal" class="border-border border-t pt-5">
        <hlm-field-content>
          <label hlmFieldLabel class="cursor-pointer" [for]="id('memos')">Memos</label>
          <hlm-field-description>Show memos that are not private.</hlm-field-description>
        </hlm-field-content>
        <hlm-switch [inputId]="id('memos')" [checked]="value().memos" (checkedChange)="change({ memos: $event })" />
      </hlm-field>
    </section>
  `,
})
export class AudienceFields {
  /** Who the settings are for, as the heading says: Visitors or Viewers. */
  readonly audience = input.required<string>();
  /** Whether Issues lists memos about living people under the settings as saved. */
  readonly memosListed = input.required<boolean>();
  /** The settings, as loaded and as changed here since. */
  readonly value = model.required<AudienceSettingsView>();

  protected readonly levels = levels;
  protected readonly segmentedTrack = segmentedTrack;
  protected readonly segmentedItem = segmentedItem;
  protected readonly levelHint = computed(() => levels.find((l) => l.value === this.value().level)?.hint ?? '');

  protected id(part: string): string {
    return `${this.audience().toLowerCase()}-${part}`;
  }

  protected change(changes: Partial<AudienceSettingsView>): void {
    this.value.update((current) => ({ ...current, ...changes }));
  }

  protected changeLevel(next: Level | undefined): void {
    if (next) {
      this.change({ level: next });
    }
  }
}
