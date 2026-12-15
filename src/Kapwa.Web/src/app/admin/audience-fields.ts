import { Component, computed, input, model } from '@angular/core';
import { HlmCheckboxImports } from '@spartan-ng/helm/checkbox';
import { HlmLabel } from '@spartan-ng/helm/label';
import { HlmNativeSelectImports } from '@spartan-ng/helm/native-select';
import { AudienceSettingsView } from '../core/models';
import { AlsoShowsKey, NameForm, alsoShows, presetOf, presets } from './audience-terms';

type Level = AudienceSettingsView['level'];

const levels: { value: Level; label: string }[] = [
  { value: 'visible', label: 'Visible' },
  { value: 'masked', label: 'Masked' },
  { value: 'hidden', label: 'Hidden' },
];

const nameForms: { value: NameForm; label: string }[] = [
  { value: 'full', label: 'Full' },
  { value: 'initial', label: 'Initial' },
  { value: 'hidden', label: 'Hidden' },
];

/** How living people show to one audience: a level and, when masked, the name form and what else shows. */
@Component({
  selector: 'app-audience-fields',
  imports: [HlmLabel, HlmCheckboxImports, HlmNativeSelectImports],
  template: `
    <section class="grid gap-3" [attr.aria-labelledby]="id('heading')">
      <h3 class="text-lg font-medium" [id]="id('heading')">{{ audience() }}</h3>
      <div class="grid gap-2">
        <label hlmLabel [for]="id('level')">Level</label>
        <hlm-native-select class="w-60" [selectId]="id('level')" [value]="value().level" (valueChange)="change({ level: $any($event) })">
          @for (level of levels; track level.value) {
            <option hlmNativeSelectOption [value]="level.value" [selected]="level.value === value().level">{{ level.label }}</option>
          }
        </hlm-native-select>
      </div>
      @if (value().level === 'masked') {
        <div class="grid gap-2">
          <label hlmLabel [for]="id('preset')">Preset</label>
          <hlm-native-select class="w-60" [selectId]="id('preset')" [value]="preset()" (valueChange)="choosePreset($any($event))">
            @for (option of presets; track option.key) {
              <option hlmNativeSelectOption [value]="option.key" [selected]="option.key === preset()">{{ option.label }}</option>
            }
            <option hlmNativeSelectOption value="custom" [selected]="preset() === 'custom'">Custom</option>
          </hlm-native-select>
        </div>
        <div class="flex flex-wrap gap-4">
          <div class="grid gap-2">
            <label hlmLabel [for]="id('given-name')">Given name</label>
            <hlm-native-select class="w-40" [selectId]="id('given-name')" [value]="value().givenName" (valueChange)="change({ givenName: $any($event) })">
              @for (form of nameForms; track form.value) {
                <option hlmNativeSelectOption [value]="form.value" [selected]="form.value === value().givenName">{{ form.label }}</option>
              }
            </hlm-native-select>
          </div>
          <div class="grid gap-2">
            <label hlmLabel [for]="id('surname')">Surname</label>
            <hlm-native-select class="w-40" [selectId]="id('surname')" [value]="value().surname" (valueChange)="change({ surname: $any($event) })">
              @for (form of nameForms; track form.value) {
                <option hlmNativeSelectOption [value]="form.value" [selected]="form.value === value().surname">{{ form.label }}</option>
              }
            </hlm-native-select>
          </div>
        </div>
        <div class="grid gap-2" role="group" [attr.aria-labelledby]="id('also-shows')">
          <span hlmLabel [id]="id('also-shows')">Also shows</span>
          @for (box of checkboxes; track box.key) {
            <div class="flex items-center gap-2">
              <hlm-checkbox [inputId]="id(box.key)" [checked]="value()[box.key]" (checkedChange)="tick(box.key, $event)" />
              <label hlmLabel [for]="id(box.key)">{{ box.label }}</label>
            </div>
          }
        </div>
      }
      <div class="flex items-center gap-2">
        <hlm-checkbox [inputId]="id('source-files')" [checked]="value().sourceFiles" (checkedChange)="change({ sourceFiles: $event })" />
        <label hlmLabel [for]="id('source-files')">Source files</label>
      </div>
    </section>
  `,
})
export class AudienceFields {
  /** Who the settings are for, as the heading says: Visitors or Viewers. */
  readonly audience = input.required<string>();
  /** The settings, as loaded and as changed here since. */
  readonly value = model.required<AudienceSettingsView>();

  protected readonly levels = levels;
  protected readonly presets = presets;
  protected readonly nameForms = nameForms;
  protected readonly checkboxes = alsoShows;
  protected readonly preset = computed(() => presetOf(this.value()));

  protected id(part: string): string {
    return `${this.audience().toLowerCase()}-${part}`;
  }

  protected change(changes: Partial<AudienceSettingsView>): void {
    this.value.update((current) => ({ ...current, ...changes }));
  }

  protected tick(key: AlsoShowsKey, checked: boolean): void {
    this.change({ [key]: checked });
  }

  /** Fills the name selects and checkboxes from the preset. Source files is not part of a preset. */
  protected choosePreset(key: string): void {
    const preset = presets.find((p) => p.key === key);
    if (preset) {
      this.change(preset.values);
    }
  }
}
