import { Injectable, InjectionToken, Type, computed, inject, signal } from '@angular/core';
import { SessionService } from '../core/session.service';
import type { LayoutEditor } from './layout-editor';
import { DrawnKey, PlacedWidget, TemplateName, WidgetWidth, homeWidgets, isOffered, offeredOf, sameLayout, templates, widgetTitle } from './widgets';

/** Loads what arranges the widgets, which most readers never open. A token, so a spec can decide when it arrives. */
export const LOAD_LAYOUT_EDITOR = new InjectionToken<() => Promise<Type<LayoutEditor>>>('LOAD_LAYOUT_EDITOR', {
  providedIn: 'root',
  factory: () => () => import('./layout-editor').then((m) => m.LayoutEditor),
});

/** The layout being arranged in Customize, which the page saves or drops. A widget the reader is not offered stays in it, undrawn. */
@Injectable()
export class LayoutDraft {
  private readonly session = inject(SessionService);

  /** The layout as it was when Customize opened. */
  private readonly before = signal<PlacedWidget[]>([]);
  readonly widgets = signal<PlacedWidget[]>([]);
  readonly drawn = computed(() => offeredOf(this.widgets(), this.session));
  /** The widgets there are to add: those the reader is offered that the layout does not hold. */
  readonly unused = computed(() =>
    (Object.keys(homeWidgets) as DrawnKey[]).filter((key) => isOffered(key, this.session) && !this.widgets().some((widget) => widget.key === key)),
  );
  readonly changed = computed(() => !sameLayout(this.widgets(), this.before()));
  /** The last change in words, for a screen reader to say. */
  readonly said = signal('');

  begin(widgets: PlacedWidget[]): void {
    this.before.set(widgets);
    this.widgets.set(widgets);
    this.said.set('');
  }

  /** Puts a template in place of the layout. */
  startFrom(name: TemplateName, title: string): void {
    this.widgets.set(templates[name]);
    this.said.set(`Started from ${title}.`);
  }

  /** Swaps the widget with the one drawn before it, for -1, or after it, for 1. At that end already, it stays. */
  move(key: DrawnKey, by: -1 | 1): void {
    const drawn = this.drawn();
    const other = drawn[drawn.findIndex((widget) => widget.key === key) + by];
    if (!other) {
      return;
    }
    const widgets = [...this.widgets()];
    const from = this.storedIndex(key);
    const to = this.storedIndex(other.key);
    [widgets[from], widgets[to]] = [widgets[to], widgets[from]];
    this.reorder(widgets, key);
  }

  /** Takes the widgets in a new order, in which the one with the key was moved. */
  reorder(widgets: PlacedWidget[], moved: DrawnKey): void {
    this.widgets.set(widgets);
    this.sayPlace(moved, 'moved to');
  }

  /** Gives the widget the next width, and after the widest the narrowest. */
  widen(key: DrawnKey): void {
    const next: Record<WidgetWidth, WidgetWidth> = { 1: 2, 2: 3, 3: 1 };
    this.widgets.update((widgets) => widgets.map((widget) => (widget.key === key ? { key, width: next[widget.width] } : widget)));
    const { width } = this.widgets()[this.storedIndex(key)];
    this.said.set(`${widgetTitle(key)} is ${width} ${width === 1 ? 'column' : 'columns'} wide.`);
  }

  remove(key: DrawnKey): void {
    this.widgets.update((widgets) => widgets.filter((widget) => widget.key !== key));
    this.said.set(`${widgetTitle(key)} removed.`);
  }

  add(key: DrawnKey): void {
    this.widgets.update((widgets) => [...widgets, { key, width: 1 }]);
    this.sayPlace(key, 'added as');
  }

  /** Where the widget is in the whole layout, the ones not drawn counted. */
  storedIndex(key: DrawnKey): number {
    return this.widgets().findIndex((widget) => widget.key === key);
  }

  private sayPlace(key: DrawnKey, how: string): void {
    const drawn = this.drawn();
    this.said.set(`${widgetTitle(key)} ${how} ${drawn.findIndex((widget) => widget.key === key) + 1} of ${drawn.length}.`);
  }
}
