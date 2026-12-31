import { Component, computed, inject, linkedSignal, viewChild } from '@angular/core';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideChevronDown, lucideRotateCcw } from '@ng-icons/lucide';
import { HlmAlertImports } from '@spartan-ng/helm/alert';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmCardImports } from '@spartan-ng/helm/card';
import { HlmCollapsibleImports } from '@spartan-ng/helm/collapsible';
import { HlmFieldImports } from '@spartan-ng/helm/field';
import { HlmInput } from '@spartan-ng/helm/input';
import { HlmSwitchImports } from '@spartan-ng/helm/switch';
import { ApiService } from '../core/api.service';
import { EditService } from '../core/edit.service';
import { ListFailed } from '../core/list-failed';
import { AdminMapsView, MapSettingsView } from '../core/models';
import { loadOnOpen, readyValue } from '../core/route-load';
import { SaveFooter } from '../core/save-footer';
import { Site, defaultSiteName } from '../core/site';
import { HasUnsavedChanges } from '../core/unsaved-changes.guard';
import { CardEdits } from './card-edits';
import { StartingPersonCard } from './starting-person-card';

/** The map settings as their fields hold them, where an empty style URL is none. */
interface MapFields {
  enabled: boolean;
  light: string;
  dark: string;
}

const noMapFields: MapFields = { enabled: false, light: '', dark: '' };

/** The settings of the instance itself, which an admin sets, one card for each area: its name, maps, and who the home page starts from. */
@Component({
  imports: [
    NgIcon,
    HlmAlertImports,
    HlmButton,
    HlmCardImports,
    HlmCollapsibleImports,
    HlmFieldImports,
    HlmInput,
    HlmSwitchImports,
    ListFailed,
    SaveFooter,
    StartingPersonCard,
  ],
  providers: [provideIcons({ lucideChevronDown, lucideRotateCcw })],
  host: {
    '(window:beforeunload)': 'onBeforeUnload($event)',
  },
  template: `
    <div class="max-w-4xl space-y-6 pb-8">
      <h1 class="text-2xl font-semibold tracking-tight">System</h1>

      @if (state(); as current) {
        @if (current.status === 'failed') {
          <app-list-failed what="the settings" (again)="settings.reload()" />
        } @else if (current.status === 'ready') {
          <form hlmCard aria-labelledby="general-heading" (submit)="$event.preventDefault(); saveSiteName()">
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
                  [value]="siteName.draft()"
                  (input)="siteName.draft.set($any($event.target).value)"
                />
                <hlm-field-description>
                  Shown in the sidebar, on the start page, in the browser tab and as the installed app's name. Leave it empty to show {{ current.value.defaultSiteName }}.
                </hlm-field-description>
              </hlm-field>
              @if (siteName.message(); as text) {
                <div hlmAlert variant="destructive" class="mt-4"><p hlmAlertDescription>{{ text }}</p></div>
              }
            </div>

            <div hlmCardFooter>
              <app-save-footer [dirty]="siteName.dirty()" [justSaved]="siteName.justSaved()" (discarded)="siteName.discard()">
                <button hlmBtn type="submit" size="sm" [disabled]="!siteName.dirty()">Save</button>
              </app-save-footer>
            </div>
          </form>

          <form hlmCard aria-labelledby="maps-heading" (submit)="$event.preventDefault(); saveMaps()">
            <div hlmCardHeader>
              <h2 hlmCardTitle id="maps-heading">Maps</h2>
              <div hlmCardAction>
                @if (!mapsAtDefaults()) {
                  <button hlmBtn type="button" variant="ghost" size="sm" (click)="maps.draft.set(defaultMaps())">
                    <ng-icon name="lucideRotateCcw" data-icon="inline-start" aria-hidden="true" />
                    <span>Reset to defaults</span>
                  </button>
                }
              </div>
            </div>

            <div hlmCardContent>
              <hlm-field-group>
                <hlm-field orientation="horizontal">
                  <hlm-field-content>
                    <label hlmFieldLabel class="cursor-pointer" for="maps-enabled">Show maps</label>
                    <hlm-field-description>
                      Visitors' browsers load the map straight from the site that hosts its style and tiles.
                    </hlm-field-description>
                  </hlm-field-content>
                  <hlm-switch inputId="maps-enabled" [checked]="maps.draft().enabled" (checkedChange)="changeMaps({ enabled: $event })" />
                </hlm-field>

                <div class="space-y-2">
                  <button
                    hlmBtn
                    type="button"
                    variant="outline"
                    size="sm"
                    aria-describedby="open-free-map-privacy"
                    (click)="changeMaps({
                      enabled: true,
                      light: current.value.maps.openFreeMapLightStyleUrl,
                      dark: current.value.maps.openFreeMapDarkStyleUrl,
                    })"
                  >
                    Use OpenFreeMap
                  </button>
                  <p hlmFieldDescription id="open-free-map-privacy">
                    A free world map that needs no key. tiles.openfreemap.org gets each visitor's IP address, this site's address and
                    the areas they look at.
                  </p>
                </div>

                <hlm-collapsible class="block" [expanded]="stylesOpen()" (expandedChange)="stylesOpen.set($event)">
                  <button hlmCollapsibleTrigger hlmBtn variant="ghost" size="sm" type="button">
                    <span>Custom styles</span>
                    <ng-icon name="lucideChevronDown" data-icon="inline-end" class="transition-transform" [class.rotate-180]="stylesOpen()" aria-hidden="true" />
                  </button>
                  <hlm-collapsible-content class="block">
                    <hlm-field-group class="pt-4">
                      <hlm-field>
                        <label hlmFieldLabel for="map-light-style">Light style URL</label>
                        <input
                          hlmInput
                          id="map-light-style"
                          type="text"
                          inputmode="url"
                          autocomplete="off"
                          spellcheck="false"
                          aria-describedby="map-style-hint"
                          [maxLength]="current.value.maps.styleUrlMax"
                          [forceInvalid]="lacksLightStyle()"
                          [value]="maps.draft().light"
                          (input)="changeMaps({ light: $any($event.target).value })"
                        />
                        <hlm-field-description id="map-style-hint">
                          A MapLibre style JSON, as an https:// or http:// address or a path on this site that starts with /. A .pmtiles
                          archive goes inside the style, as one of its sources.
                        </hlm-field-description>
                        @if (lacksLightStyle()) {
                          <hlm-field-error forceShow>Enter a light style URL, or use OpenFreeMap.</hlm-field-error>
                        }
                      </hlm-field>

                      <hlm-field>
                        <label hlmFieldLabel for="map-dark-style">Dark style URL</label>
                        <input
                          hlmInput
                          id="map-dark-style"
                          type="text"
                          inputmode="url"
                          autocomplete="off"
                          spellcheck="false"
                          aria-describedby="map-dark-style-hint"
                          [maxLength]="current.value.maps.styleUrlMax"
                          [value]="maps.draft().dark"
                          (input)="changeMaps({ dark: $any($event.target).value })"
                        />
                        <hlm-field-description id="map-dark-style-hint">Leave it empty to show the light style in the dark theme too.</hlm-field-description>
                      </hlm-field>
                    </hlm-field-group>
                  </hlm-collapsible-content>
                </hlm-collapsible>
              </hlm-field-group>
              @if (maps.message(); as text) {
                <div hlmAlert variant="destructive" class="mt-4"><p hlmAlertDescription>{{ text }}</p></div>
              }
            </div>

            <div hlmCardFooter>
              <app-save-footer [dirty]="maps.dirty()" [justSaved]="maps.justSaved()" (discarded)="maps.discard()">
                <button hlmBtn type="submit" size="sm" [disabled]="!maps.dirty() || lacksLightStyle()">Save</button>
              </app-save-footer>
            </div>
          </form>
        }
      }

      <app-starting-person-card />
    </div>
  `,
})
export class SystemPage implements HasUnsavedChanges {
  private readonly api = inject(ApiService);
  private readonly edit = inject(EditService);
  private readonly site = inject(Site);

  protected readonly settings = loadOnOpen(() => this.api.adminSystem());
  protected readonly state = this.settings.state;
  private readonly loaded = readyValue(this.state);
  /** The site name, empty while it is unset. */
  protected readonly siteName = new CardEdits(
    () => this.loaded()?.siteName ?? '',
    (name) => name.trim(),
  );

  protected readonly maps = new CardEdits(() => asMapFields(this.loaded()?.maps), trimmed);
  protected readonly defaultMaps = computed(() => asMapFields(this.loaded()?.maps.defaults));
  protected readonly mapsAtDefaults = computed(() => sameMaps(this.maps.entered(), this.defaultMaps()));
  /** Whether maps are on with no style to draw them with, which the server refuses. */
  protected readonly lacksLightStyle = computed(() => this.maps.entered().enabled && this.maps.entered().light === '');
  /** Whether the style URLs show: from the start when an admin set their own, and otherwise once they are asked for or needed. */
  protected readonly stylesOpen = linkedSignal(() => hasOwnStyles(this.loaded()?.maps));

  private readonly startingPerson = viewChild.required(StartingPersonCard);

  /** Used by `unsavedChangesGuard` to warn before navigating away with unsaved edits. */
  hasUnsavedChanges(): boolean {
    return this.siteName.dirty() || this.maps.dirty() || this.startingPerson().dirty();
  }

  protected onBeforeUnload(event: BeforeUnloadEvent): void {
    if (this.hasUnsavedChanges()) {
      event.preventDefault();
    }
  }

  protected saveSiteName(): void {
    this.siteName.save(
      (name) => this.edit.setSiteName(name || null),
      (_, name) => this.site.name.set(name || (this.loaded()?.defaultSiteName ?? defaultSiteName)),
    );
  }

  protected changeMaps(change: Partial<MapFields>): void {
    this.maps.draft.update((maps) => ({ ...maps, ...change }));
    if (this.lacksLightStyle()) {
      this.stylesOpen.set(true);
    }
  }

  protected saveMaps(): void {
    if (this.lacksLightStyle()) {
      return;
    }
    this.maps.save(
      ({ enabled, light, dark }) => this.edit.setMaps({ enabled, lightStyleUrl: light || null, darkStyleUrl: dark || null }),
      (shown) => this.site.maps.set(shown),
    );
  }
}

function asMapFields(settings: MapSettingsView | undefined): MapFields {
  return settings
    ? { enabled: settings.enabled, light: settings.lightStyleUrl ?? '', dark: settings.darkStyleUrl ?? '' }
    : noMapFields;
}

function trimmed({ enabled, light, dark }: MapFields): MapFields {
  return { enabled, light: light.trim(), dark: dark.trim() };
}

function sameMaps(a: MapFields, b: MapFields): boolean {
  return a.enabled === b.enabled && a.light === b.light && a.dark === b.dark;
}

/** Whether a style is set that is not OpenFreeMap's, which the button fills in. */
function hasOwnStyles(maps: AdminMapsView | undefined): boolean {
  if (!maps) {
    return false;
  }
  const { light, dark } = asMapFields(maps);
  return (light !== '' && light !== maps.openFreeMapLightStyleUrl) || (dark !== '' && dark !== maps.openFreeMapDarkStyleUrl);
}
