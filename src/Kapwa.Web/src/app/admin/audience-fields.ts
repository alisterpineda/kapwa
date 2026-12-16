import { Component, OnInit, computed, input, model, signal } from '@angular/core';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideChevronDown } from '@ng-icons/lucide';
import { HlmBadge } from '@spartan-ng/helm/badge';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmCheckboxImports } from '@spartan-ng/helm/checkbox';
import { HlmCollapsibleImports } from '@spartan-ng/helm/collapsible';
import { HlmLabel } from '@spartan-ng/helm/label';
import { HlmSwitchImports } from '@spartan-ng/helm/switch';
import { HlmToggleGroupImports } from '@spartan-ng/helm/toggle-group';
import { AudienceSettingsView } from '../core/models';
import { AlsoShowsKey, NameForm, alsoShows, presetOf, presets } from './audience-terms';

type Level = AudienceSettingsView['level'];

const levels: { value: Level; label: string; hint: string }[] = [
  { value: 'visible', label: 'Visible', hint: 'Full profile and details.' },
  { value: 'masked', label: 'Masked', hint: 'Limited name and selected details.' },
  { value: 'hidden', label: 'Hidden', hint: 'Omitted from the tree and search.' },
];

const nameForms: { value: NameForm; label: string }[] = [
  { value: 'full', label: 'Full' },
  { value: 'initial', label: 'Initial' },
  { value: 'hidden', label: 'Hidden' },
];

const nameFields: { field: 'givenName' | 'surname'; idPart: string; label: string }[] = [
  { field: 'givenName', idPart: 'given-name-label', label: 'Given name' },
  { field: 'surname', idPart: 'surname-label', label: 'Surname' },
];

const toggleItemClass =
  'text-muted-foreground hover:text-foreground data-[state=on]:bg-background data-[state=on]:text-foreground flex-1 rounded-md! border-0 bg-transparent hover:bg-transparent data-[state=on]:shadow-xs';

/** How living people show to one audience: a level and, when masked, presets with optional custom details. */
@Component({
  selector: 'app-audience-fields',
  imports: [
    NgIcon,
    HlmBadge,
    HlmButton,
    HlmCheckboxImports,
    HlmCollapsibleImports,
    HlmLabel,
    HlmSwitchImports,
    HlmToggleGroupImports,
  ],
  providers: [provideIcons({ lucideChevronDown })],
  template: `
    <section class="space-y-5" [attr.aria-labelledby]="id('heading')">
      <h3 class="sr-only" [id]="id('heading')">{{ audience() }}</h3>

      <!-- Visibility level -->
      <div class="space-y-2" role="group" [attr.aria-labelledby]="id('level-label')">
        <span hlmLabel [id]="id('level-label')">Visibility</span>
        <hlm-toggle-group
          class="bg-muted w-full max-w-xs rounded-lg p-[3px]"
          type="single"
          size="sm"
          [nullable]="false"
          [value]="value().level"
          (valueChange)="changeLevel($any($event))"
        >
          @for (level of levels; track level.value) {
            <button
              hlmToggleGroupItem
              [class]="toggleItemClass"
              type="button"
              [id]="id('level-' + level.value)"
              [value]="level.value"
            >
              {{ level.label }}
            </button>
          }
        </hlm-toggle-group>
        <p class="text-muted-foreground text-xs">{{ levelHint() }}</p>
      </div>

      @if (value().level === 'masked') {
        <!-- Presets -->
        <div class="space-y-2.5" role="group" [attr.aria-labelledby]="id('preset-label')">
          <div class="flex items-center gap-2">
            <span hlmLabel [id]="id('preset-label')">Preset</span>
            @if (preset() === 'custom') {
              <span hlmBadge variant="secondary">Custom</span>
            }
          </div>
          <div class="flex flex-wrap gap-1.5">
            @for (option of presets; track option.key) {
              @let active = preset() === option.key;
              <button
                hlmBtn
                type="button"
                size="sm"
                [variant]="active ? 'secondary' : 'outline'"
                [class]="active ? 'border-foreground/20 border font-medium shadow-none' : 'text-muted-foreground font-normal shadow-none'"
                [attr.aria-pressed]="active"
                (click)="choosePreset(option.key)"
              >
                {{ option.label }}
              </button>
            }
          </div>
        </div>

        <!-- Collapsible custom details -->
        <hlm-collapsible [expanded]="customizeOpen()" (expandedChange)="customizeOpen.set($event)" class="block">
          <button
            hlmCollapsibleTrigger
            type="button"
            class="text-muted-foreground hover:text-foreground inline-flex cursor-pointer items-center gap-1.5 text-xs font-medium transition-colors"
          >
            <span>Customize details</span>
            <ng-icon
              name="lucideChevronDown"
              class="text-sm transition-transform"
              [class.rotate-180]="customizeOpen()"
              aria-hidden="true"
            />
          </button>

          <hlm-collapsible-content class="block space-y-5 pt-4">
            <div class="grid gap-4 sm:grid-cols-2">
              @for (part of nameFields; track part.field) {
                <div class="space-y-2" role="group" [attr.aria-labelledby]="id(part.idPart)">
                  <span hlmLabel class="text-muted-foreground text-xs" [id]="id(part.idPart)">{{ part.label }}</span>
                  <hlm-toggle-group
                    class="bg-muted w-full rounded-lg p-[3px]"
                    type="single"
                    size="sm"
                    [nullable]="false"
                    [value]="value()[part.field]"
                    (valueChange)="changeName(part.field, $any($event))"
                  >
                    @for (form of nameForms; track form.value) {
                      <button hlmToggleGroupItem [class]="toggleItemClass" type="button" [value]="form.value">
                        {{ form.label }}
                      </button>
                    }
                  </hlm-toggle-group>
                </div>
              }
            </div>

            <div class="space-y-2.5" role="group" [attr.aria-labelledby]="id('also-shows')">
              <span hlmLabel class="text-muted-foreground text-xs" [id]="id('also-shows')">Also shows</span>
              <div class="grid gap-x-4 gap-y-2.5 sm:grid-cols-2">
                @for (box of checkboxes; track box.key) {
                  <label class="flex cursor-pointer items-center gap-2.5 text-sm" [for]="id(box.key)">
                    <hlm-checkbox [inputId]="id(box.key)" [checked]="value()[box.key]" (checkedChange)="tick(box.key, $event)" />
                    <span>{{ box.label }}</span>
                  </label>
                }
              </div>
            </div>
          </hlm-collapsible-content>
        </hlm-collapsible>
      }

      <!-- Source files -->
      <div class="border-border flex items-center justify-between gap-4 border-t pt-5">
        <label class="cursor-pointer space-y-0.5" [for]="id('source-files')">
          <span class="block text-sm font-medium">Source files</span>
          <span class="text-muted-foreground block text-xs">Show uploaded scans and documents.</span>
        </label>
        <hlm-switch
          [inputId]="id('source-files')"
          [checked]="value().sourceFiles"
          (checkedChange)="change({ sourceFiles: $event })"
        />
      </div>
    </section>
  `,
})
export class AudienceFields implements OnInit {
  /** Who the settings are for, as the heading says: Visitors or Viewers. */
  readonly audience = input.required<string>();
  /** The settings, as loaded and as changed here since. */
  readonly value = model.required<AudienceSettingsView>();

  protected readonly levels = levels;
  protected readonly presets = presets;
  protected readonly nameForms = nameForms;
  protected readonly nameFields = nameFields;
  protected readonly toggleItemClass = toggleItemClass;
  protected readonly checkboxes = alsoShows;
  protected readonly preset = computed(() => presetOf(this.value()));
  protected readonly levelHint = computed(() => levels.find((l) => l.value === this.value().level)?.hint ?? '');
  /** Opens automatically on load only when the loaded settings don't match a preset; never auto-collapses during edits. */
  protected readonly customizeOpen = signal(false);

  ngOnInit(): void {
    this.customizeOpen.set(this.preset() === 'custom');
  }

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

  protected changeName(field: 'givenName' | 'surname', next: NameForm | undefined): void {
    if (next) {
      this.change({ [field]: next });
    }
  }

  protected tick(key: AlsoShowsKey, checked: boolean): void {
    this.change({ [key]: checked });
  }

  /** Fills the name forms and checkboxes from the preset. Source files is not part of a preset. */
  protected choosePreset(key: string): void {
    const preset = presets.find((p) => p.key === key);
    if (preset) {
      this.change(preset.values);
    }
  }
}
