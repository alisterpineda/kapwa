import { Component, computed, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideBook, lucideFileText, lucideLandmark, lucideMapPin, lucideNotebookPen, lucideUsers } from '@ng-icons/lucide';
import { HlmItemImports } from '@spartan-ng/helm/item';
import { label, unnamedPersonName } from '../core/labels';
import { NamedRecordView } from '../core/models';
import { recordNouns, recordPages } from '../core/record-kinds';
import { joinKnown, lifeYears } from '../persons/person-lines';

/** What the record is called in a list. */
export function recordName({ type, untrusted }: NamedRecordView): string {
  return untrusted.title || (type === 'person' ? unnamedPersonName : recordNouns[type]);
}

/** A row that leads to a record: its kind's icon, its name, and under it its kind with what tells it apart. What is projected stands at the right. */
@Component({
  selector: 'li[appKeptRecord]',
  imports: [HlmItemImports, NgIcon, RouterLink],
  providers: [provideIcons({ lucideBook, lucideFileText, lucideLandmark, lucideMapPin, lucideNotebookPen, lucideUsers })],
  template: `
    <div hlmItem size="xs">
      <div hlmItemMedia variant="icon" class="text-muted-foreground"><ng-icon [name]="page().icon" aria-hidden="true" /></div>
      <div hlmItemContent class="min-w-0">
        <a hlmItemTitle class="no-underline hover:underline" [routerLink]="[page().path, record().id]">{{ name() }}</a>
        <p hlmItemDescription>{{ about() }}</p>
      </div>
      <div hlmItemActions class="self-start"><ng-content /></div>
    </div>
  `,
})
export class KeptRecord {
  readonly record = input.required<NamedRecordView>({ alias: 'appKeptRecord' });

  protected readonly page = computed(() => recordPages[this.record().type]);
  protected readonly name = computed(() => recordName(this.record()));
  protected readonly about = computed(() => {
    const { type, life, state, untrusted } = this.record();
    return joinKnown([recordNouns[type], lifeYears(life), untrusted.locator, label(state)]);
  });
}
