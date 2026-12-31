import { CdkDrag, CdkDragDrop, CdkDragHandle, CdkDropList, moveItemInArray } from '@angular/cdk/drag-drop';
import { Component, ElementRef, Injector, afterNextRender, inject } from '@angular/core';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideArrowLeft, lucideArrowRight, lucideGripVertical, lucideMoveHorizontal, lucideX } from '@ng-icons/lucide';
import { HlmButton } from '@spartan-ng/helm/button';
import { AddWidget } from './add-widget';
import { HomeWidget } from './home-widget';
import { LayoutDraft } from './layout-draft';
import { WidgetFrame } from './widget-card';
import { DrawnKey, gridClass, spanClasses, widgetTitle } from './widgets';

/** The home page in Customize: its widgets, each with the buttons that arrange it, and the ones there are to add. */
@Component({
  selector: 'app-layout-editor',
  imports: [AddWidget, CdkDrag, CdkDragHandle, CdkDropList, HlmButton, HomeWidget, NgIcon, WidgetFrame],
  providers: [provideIcons({ lucideArrowLeft, lucideArrowRight, lucideGripVertical, lucideMoveHorizontal, lucideX })],
  host: { class: '@container/home block' },
  template: `
    <div class="grid items-start gap-6 @5xl/home:grid-cols-[minmax(0,1fr)_17rem]">
      <div class="@container/widgets">
        <div [class]="gridClass + ' [&_.cdk-drag-placeholder]:opacity-40'" cdkDropList cdkDropListOrientation="mixed" (cdkDropListDropped)="drop($event)">
          @for (widget of draft.drawn(); track widget.key) {
            @let title = titleOf(widget.key);
            <div cdkDrag [class]="spanClasses[widget.width]" [appWidgetFrame]="{ handle, actions }">
              <ng-template #handle>
                <span cdkDragHandle class="text-muted-foreground flex cursor-grab touch-none" aria-hidden="true"><ng-icon name="lucideGripVertical" /></span>
              </ng-template>
              <ng-template #actions>
                <button hlmBtn type="button" variant="ghost" size="icon-sm" class="aria-disabled:opacity-50" [attr.aria-label]="'Move ' + title + ' earlier'" [attr.aria-disabled]="$first" [attr.data-control]="widget.key + ':earlier'" (click)="move(widget.key, -1)">
                  <ng-icon name="lucideArrowLeft" />
                </button>
                <button hlmBtn type="button" variant="ghost" size="icon-sm" class="aria-disabled:opacity-50" [attr.aria-label]="'Move ' + title + ' later'" [attr.aria-disabled]="$last" [attr.data-control]="widget.key + ':later'" (click)="move(widget.key, 1)">
                  <ng-icon name="lucideArrowRight" />
                </button>
                <button hlmBtn type="button" variant="ghost" size="icon-sm" class="hidden @2xl/widgets:inline-flex" [attr.aria-label]="'Change width of ' + title" (click)="draft.widen(widget.key)">
                  <ng-icon name="lucideMoveHorizontal" />
                </button>
                <button hlmBtn type="button" variant="ghost" size="icon-sm" [attr.aria-label]="'Remove ' + title" [attr.data-control]="widget.key + ':remove'" (click)="remove(widget.key, $index)">
                  <ng-icon name="lucideX" />
                </button>
              </ng-template>
              <app-home-widget [key]="widget.key" />
            </div>
          }
        </div>
      </div>
      <app-add-widget [widgets]="draft.unused()" (added)="add($event)" />
    </div>
  `,
})
export class LayoutEditor {
  protected readonly draft = inject(LayoutDraft);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly injector = inject(Injector);

  protected readonly gridClass = gridClass;
  protected readonly spanClasses = spanClasses;
  protected readonly titleOf = widgetTitle;

  /** The button used goes with its widget, and an element that is moved loses the focus. */
  protected move(key: DrawnKey, by: -1 | 1): void {
    this.draft.move(key, by);
    this.focus(`[data-control="${key}:${by === -1 ? 'earlier' : 'later'}"]`);
  }

  /** The indexes count the widgets drawn, and the layout can hold others between them. */
  protected drop({ previousIndex, currentIndex }: Pick<CdkDragDrop<unknown>, 'previousIndex' | 'currentIndex'>): void {
    if (previousIndex === currentIndex) {
      return;
    }
    const [moved, target] = [previousIndex, currentIndex].map((index) => this.draft.drawn()[index].key);
    const widgets = [...this.draft.widgets()];
    moveItemInArray(widgets, this.draft.storedIndex(moved), this.draft.storedIndex(target));
    this.draft.reorder(widgets, moved);
  }

  /** After the widget at `index` is gone, the keyboard is on the next one's button, or on the list of widgets to add. */
  protected remove(key: DrawnKey, index: number): void {
    this.draft.remove(key);
    const next = this.draft.drawn()[index];
    this.focus(next ? `[data-control="${next.key}:remove"]` : '[data-add]');
  }

  /** The button used goes from the list with its widget, so the next one there takes the keyboard, or the widget added once the list is empty. */
  protected add(key: DrawnKey): void {
    const index = this.draft.unused().indexOf(key);
    this.draft.add(key);
    const left = this.draft.unused();
    const next = left[Math.min(index, left.length - 1)];
    this.focus(next ? `[data-add="${next}"]` : `[data-control="${key}:remove"]`);
  }

  /** Puts the keyboard on the first element that matches, once what was changed is drawn. */
  private focus(selector: string): void {
    afterNextRender(() => this.host.nativeElement.querySelector<HTMLElement>(selector)?.focus(), { injector: this.injector });
  }
}
