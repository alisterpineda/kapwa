import { Component, OnInit, effect, input, output, signal, untracked } from '@angular/core';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideTrash2 } from '@ng-icons/lucide';
import { HlmAlertImports } from '@spartan-ng/helm/alert';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmFieldImports } from '@spartan-ng/helm/field';
import { HlmTabsImports } from '@spartan-ng/helm/tabs';
import { HlmTextarea } from '@spartan-ng/helm/textarea';
import { Language } from '../core/models';
import { LanguagePicker } from './language-picker';
import { Problems, TextForm, emptyTranslation, isBlank, nextKey, openingTab, tabOfTextProblem, textProblemKey } from './citation-form';

/**
 * The record's own words and their translations, one tab each. The tab shown first is the translation in the reader's
 * language when there is one; it is chosen once, so typing never moves it. An editor writes the texts here, adds a
 * translation by picking its language and removes one.
 */
@Component({
  selector: 'app-citation-text',
  imports: [HlmTabsImports, HlmTextarea, HlmAlertImports, HlmButton, HlmFieldImports, LanguagePicker, NgIcon],
  providers: [provideIcons({ lucideTrash2 })],
  host: { class: 'flex min-h-0 flex-1 flex-col' },
  template: `
    <hlm-tabs [tab]="active()" (tabActivated)="active.set($event)" class="min-h-0 flex-1">
      <div class="flex items-center gap-1">
        <hlm-tabs-list class="max-w-full overflow-x-auto overflow-y-hidden" aria-label="Texts">
          <button hlmTabsTrigger="transcription" type="button">Transcription</button>
          @for (row of text().translations; track row.key) {
            <button [hlmTabsTrigger]="row.language" type="button">{{ row.languageName }}</button>
          }
        </hlm-tabs-list>
        @if (canEdit()) {
          <app-language-picker [taken]="taken()" (picked)="add($event)" />
        }
      </div>
      <div hlmTabsContent="transcription" class="flex min-h-0 flex-col gap-2 overflow-y-auto">
        @if (canEdit()) {
          <textarea
            hlmTextarea
            class="min-h-40 flex-1 resize-none"
            aria-label="Transcription"
            placeholder="The record's words, as written"
            data-transcription
            [value]="text().transcription"
            (input)="setTranscription($any($event.target).value)"
          ></textarea>
          @if (shown()[problemKey('transcription')]; as message) {
            <hlm-field-error forceShow>{{ message }}</hlm-field-error>
          }
        } @else if (isBlank(text().transcription)) {
          <p class="text-muted-foreground text-sm">No transcription.</p>
        } @else {
          <div class="whitespace-pre-wrap" data-text>{{ text().transcription }}</div>
        }
      </div>
      @for (row of text().translations; track row.key) {
        <div [hlmTabsContent]="row.language" class="flex min-h-0 flex-col gap-2 overflow-y-auto">
          @if (row.changed && !row.stillMatches) {
            <div hlmAlert class="has-data-[slot=alert-action]:pe-28" data-transcription-changed>
              <p hlmAlertDescription>The transcription has changed since this translation was saved.</p>
              @if (canEdit()) {
                <div hlmAlertAction>
                  <button hlmBtn variant="secondary" size="xs" type="button" (click)="stillMatches(row.key)">
                    Still matches
                  </button>
                </div>
              }
            </div>
          }
          @if (canEdit()) {
            <textarea
              hlmTextarea
              class="min-h-40 flex-1 resize-none"
              [attr.aria-label]="row.languageName + ' translation'"
              data-translation
              [value]="row.text"
              (input)="setTranslation(row.key, $any($event.target).value)"
            ></textarea>
            @if (shown()[problemKey(row.language)]; as message) {
              <hlm-field-error forceShow>{{ message }}</hlm-field-error>
            }
            <div>
              <button hlmBtn variant="ghost" size="sm" type="button" (click)="remove(row.key)">
                <ng-icon name="lucideTrash2" data-icon="inline-start" aria-hidden="true" />Remove translation
              </button>
            </div>
          } @else {
            <div class="whitespace-pre-wrap" data-text>{{ row.text }}</div>
          }
        </div>
      }
    </hlm-tabs>
  `,
})
export class CitationText implements OnInit {
  readonly text = input.required<TextForm>();
  readonly canEdit = input(false);
  /** The problems being shown. */
  readonly shown = input<Problems>({});
  /** How many saves a problem has blocked; each one moves to the tab of the first text with a problem. */
  readonly blocked = input(0);
  readonly changed = output<TextForm>();

  protected readonly active = signal('transcription');
  protected readonly isBlank = isBlank;
  protected readonly problemKey = textProblemKey;
  private seen = 0;

  constructor() {
    effect(() => {
      const blocked = this.blocked();
      if (blocked === this.seen) {
        return;
      }
      this.seen = blocked;
      const tab = Object.keys(untracked(this.shown)).map(tabOfTextProblem).find((found) => found !== null);
      if (tab != null) {
        this.active.set(tab);
      }
    });
  }

  ngOnInit(): void {
    this.seen = this.blocked();
    this.active.set(openingTab(this.text().translations.map((row) => row.language), navigator.languages));
  }

  protected taken(): string[] {
    return this.text().translations.map((row) => row.language);
  }

  protected setTranscription(transcription: string): void {
    this.changed.emit({ ...this.text(), transcription });
  }

  protected setTranslation(key: number, text: string): void {
    this.changed.emit({
      ...this.text(),
      translations: this.text().translations.map((row) => (row.key === key ? { ...row, text } : row)),
    });
  }

  /** Records that the translation still matches the transcription, so the next save says so. */
  protected stillMatches(key: number): void {
    this.changed.emit({
      ...this.text(),
      translations: this.text().translations.map((row) => (row.key === key ? { ...row, stillMatches: true } : row)),
    });
  }

  protected add(language: Language): void {
    const rows = this.text().translations;
    const row = emptyTranslation(nextKey(rows), language.tag, language.name);
    this.active.set(row.language);
    this.changed.emit({ ...this.text(), translations: [...rows, row] });
  }

  protected remove(key: number): void {
    this.active.set('transcription');
    this.changed.emit({ ...this.text(), translations: this.text().translations.filter((row) => row.key !== key) });
  }
}
