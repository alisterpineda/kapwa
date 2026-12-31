import { Component, input, output } from '@angular/core';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucidePlus } from '@ng-icons/lucide';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmCardImports } from '@spartan-ng/helm/card';
import { HlmItemImports } from '@spartan-ng/helm/item';
import { DrawnKey, homeWidgets } from './widgets';

/** The widgets that are not on the home page, each with a button that adds it. */
@Component({
  selector: 'app-add-widget',
  imports: [HlmButton, HlmCardImports, HlmItemImports, NgIcon],
  providers: [provideIcons({ lucidePlus })],
  host: { class: 'block' },
  template: `
    <section hlmCard>
      <header hlmCardHeader>
        <h2 hlmCardTitle>Add a widget</h2>
      </header>
      <div hlmCardContent>
        @if (widgets().length === 0) {
          <p class="text-muted-foreground">Every widget is on your home page.</p>
        } @else {
          <ul class="divide-y divide-border">
            @for (key of widgets(); track key) {
              @let widget = info[key];
              <li hlmItem size="xs" class="rounded-none px-0">
                <div hlmItemContent>
                  <div hlmItemTitle>{{ widget.title }}</div>
                  <p hlmItemDescription>{{ widget.about }}</p>
                </div>
                <div hlmItemActions>
                  <button hlmBtn type="button" variant="outline" size="icon-sm" [attr.aria-label]="'Add ' + widget.title" [attr.data-add]="key" (click)="added.emit(key)">
                    <ng-icon name="lucidePlus" />
                  </button>
                </div>
              </li>
            }
          </ul>
        }
      </div>
    </section>
  `,
})
export class AddWidget {
  readonly widgets = input.required<DrawnKey[]>();
  readonly added = output<DrawnKey>();

  protected readonly info = homeWidgets;
}
