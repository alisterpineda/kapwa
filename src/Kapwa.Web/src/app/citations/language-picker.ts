import { Component, computed, inject, input, output, signal } from '@angular/core';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucidePlus } from '@ng-icons/lucide';
import { BrnDialogState } from '@spartan-ng/brain/dialog';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmCommandImports } from '@spartan-ng/helm/command';
import { HlmFieldImports } from '@spartan-ng/helm/field';
import { HlmPopoverImports } from '@spartan-ng/helm/popover';
import { HlmTooltip } from '@spartan-ng/helm/tooltip';
import { ApiService } from '../core/api.service';
import { Language } from '../core/models';

/** The picker narrows the list itself, so the command shows every language it is given. */
const keepEvery = () => true;

/** The most languages shown at once. */
const shownMost = 50;

let nextId = 0;

/**
 * A plus button that opens a searchable list of the accepted languages the citation has no translation in yet. The
 * list is asked for the first time it opens, never before.
 */
@Component({
  selector: 'app-language-picker',
  imports: [HlmButton, HlmCommandImports, HlmFieldImports, HlmPopoverImports, HlmTooltip, NgIcon],
  providers: [provideIcons({ lucidePlus })],
  host: { class: 'inline-block' },
  template: `
    <hlm-popover align="end" sideOffset="4" [state]="state()" (stateChanged)="changed($event)">
      <button
        hlmBtn
        hlmPopoverTrigger
        variant="ghost"
        size="icon-sm"
        type="button"
        aria-label="Add translation"
        hlmTooltip="Add translation"
        data-add-translation
      >
        <ng-icon name="lucidePlus" aria-hidden="true" />
      </button>
      <hlm-popover-content class="p-0" *hlmPopoverPortal="let ctx">
        <hlm-command [filter]="keepEvery" [search]="query()" (searchChange)="query.set($event)">
          <hlm-command-input placeholder="Search languages" [inputId]="inputId" />
          <hlm-command-list aria-label="Languages">
            @if (shown().length > 0) {
              <hlm-command-group>
                @for (language of shown(); track language.tag) {
                  <button hlmCommandItem data-language-option [value]="language.tag" (selected)="pick(language)">
                    <span>{{ language.name }}</span>
                    <span class="text-muted-foreground ms-auto text-xs">{{ language.tag }}</span>
                  </button>
                }
              </hlm-command-group>
            }
            @if (failed()) {
              <hlm-field-error forceShow class="block px-2 py-1.5">The languages could not be loaded. Try again.</hlm-field-error>
            } @else if (loaded() && shown().length === 0) {
              <div hlmCommandEmpty>No language by that name.</div>
            }
          </hlm-command-list>
        </hlm-command>
      </hlm-popover-content>
    </hlm-popover>
  `,
})
export class LanguagePicker {
  /** The tags of the languages the citation already has a translation in. */
  readonly taken = input<string[]>([]);
  readonly picked = output<Language>();

  protected readonly keepEvery = keepEvery;
  protected readonly inputId = `language-picker-${nextId++}`;
  private readonly api = inject(ApiService);
  protected readonly state = signal<BrnDialogState>('closed');
  protected readonly query = signal('');
  private readonly languages = signal<Language[]>([]);
  protected readonly loaded = signal(false);
  protected readonly failed = signal(false);

  protected readonly shown = computed(() => {
    const taken = this.taken();
    const typed = this.query().trim().toLowerCase();
    const free = this.languages().filter((language) => !taken.includes(language.tag));
    if (typed === '') {
      return free.slice(0, shownMost);
    }
    const byTag = free.filter((language) => language.tag.toLowerCase() === typed);
    const byName = free.filter((language) => language.tag.toLowerCase() !== typed && language.name.toLowerCase().includes(typed));
    return [...byTag, ...byName].slice(0, shownMost);
  });

  protected changed(state: BrnDialogState): void {
    this.state.set(state);
    if (state === 'open') {
      this.query.set('');
      if (!this.loaded()) {
        this.failed.set(false);
        this.api.languages().subscribe({
          next: (languages) => {
            this.languages.set([...languages].sort((a, b) => a.name.localeCompare(b.name)));
            this.loaded.set(true);
          },
          error: () => this.failed.set(true),
        });
      }
    }
  }

  protected pick(language: Language): void {
    this.state.set('closed');
    this.picked.emit(language);
  }
}
