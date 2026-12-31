import type { Role, SessionService } from '../core/session.service';

/** Every widget the home page can hold, by the name a layout is stored with. */
export type WidgetKey =
  | 'continue'
  | 'loose-ends'
  | 'latest-changes'
  | 'open-memos'
  | 'pinned'
  | 'on-this-day'
  | 'family'
  | 'someone-to-meet'
  | 'how-related'
  | 'surnames'
  | 'recent-citations'
  | 'recent-people';

/** How many of the grid's columns a widget takes, where there is room for them. */
export type WidgetWidth = 1 | 2 | 3;

/** A widget where a layout has it. */
export interface PlacedWidget {
  key: WidgetKey;
  width: WidgetWidth;
}

export interface DrawnWidget extends PlacedWidget {
  key: DrawnKey;
}

export type TemplateName = 'research' | 'family';

export type Templates = Record<TemplateName, PlacedWidget[]>;

/** A reader's layout as it is kept: a template by its name, or widgets of their own. Both are null until they customize it. */
export interface StoredLayout {
  template: TemplateName | null;
  widgets: { key: string; width: number }[] | null;
}

/** What Customize says of a widget, and who is offered it. */
export interface WidgetInfo {
  title: string;
  /** What it shows, in the few words "Add a widget" has room for. */
  about: string;
  offered(session: SessionService): boolean;
}

/** The widgets that can be drawn, in the order "Add a widget" lists them. */
export const homeWidgets = {
  continue: { title: 'Continue', about: 'What you last opened or edited', offered: (session) => session.user() !== null },
  'loose-ends': { title: 'Loose ends', about: 'Issues, unlinked names, uncited facts', offered: (session) => session.readsAll() },
  'latest-changes': { title: 'Latest changes', about: 'What was saved to the tree last', offered: (session) => session.readsAll() },
  'open-memos': { title: 'Open memos', about: 'Questions still open', offered: (session) => session.readsKind('memos') },
  pinned: { title: 'Pinned', about: 'Records you keep at hand', offered: (session) => session.user() !== null },
  'on-this-day': { title: 'On this day', about: 'Anniversaries from the tree', offered: () => true },
  family: { title: 'Your family', about: 'Your parents and grandparents', offered: () => true },
  'someone-to-meet': { title: 'Someone to meet', about: 'A different person each day', offered: () => true },
  'how-related': { title: 'How are we related?', about: 'Compare people in the tree', offered: () => true },
  surnames: { title: 'Surnames', about: 'The most common surnames', offered: () => true },
  'recent-citations': { title: 'Recent citations', about: 'Added last', offered: () => true },
  'recent-people': { title: 'Recent people', about: 'Added last', offered: () => true },
} satisfies Partial<Record<WidgetKey, WidgetInfo>>;

/** A widget that can be drawn. */
export type DrawnKey = keyof typeof homeWidgets;

/** Whether the reader is offered the widget. One that is not stays in a layout that holds it, undrawn. */
export function isOffered(key: WidgetKey, session: SessionService): key is DrawnKey {
  return key in homeWidgets && homeWidgets[key as DrawnKey].offered(session);
}

/** The widgets of a layout that the reader is offered, in order. */
export function offeredOf(widgets: PlacedWidget[], session: SessionService): DrawnWidget[] {
  return widgets.filter((widget): widget is DrawnWidget => isOffered(widget.key, session));
}

/** What the widget is called, on its card and in Customize. */
export function widgetTitle(key: DrawnKey): string {
  return homeWidgets[key].title;
}

/** The layouts to start from. Whoever keeps one unchanged gets what is later changed in it. */
export const templates: Templates = {
  research: [
    { key: 'continue', width: 2 },
    { key: 'loose-ends', width: 1 },
    { key: 'latest-changes', width: 2 },
    { key: 'open-memos', width: 1 },
    { key: 'pinned', width: 1 },
    { key: 'on-this-day', width: 2 },
  ],
  family: [
    { key: 'family', width: 3 },
    { key: 'someone-to-meet', width: 1 },
    { key: 'on-this-day', width: 1 },
    { key: 'how-related', width: 1 },
    { key: 'surnames', width: 1 },
    { key: 'recent-people', width: 2 },
  ],
};

/** How many records a widget that lists the newest shows. */
export const recentCount = 4;

/** The grid the widgets stand in, inside a `@container/widgets`: one column on a phone, then two, then three. */
export const gridClass = 'grid items-start gap-4 @2xl/widgets:grid-cols-2 @4xl/widgets:grid-cols-3';

/** The columns a widget of each width takes of the grid. */
export const spanClasses: Record<WidgetWidth, string> = {
  1: '',
  2: '@2xl/widgets:col-span-2',
  3: '@2xl/widgets:col-span-2 @4xl/widgets:col-span-3',
};

/** The template of a reader who has not customized: Research for those who edit the tree, Family for everyone else. */
export function startingTemplate(role: Role | undefined): TemplateName {
  return role === 'admin' || role === 'editor' ? 'research' : 'family';
}

/** The widgets a kept layout stands for, in order, without those the app does not know. */
export function layoutOf(
  stored: StoredLayout,
  role: Role | undefined,
  from: Templates = templates,
  known = Object.keys(homeWidgets) as WidgetKey[],
): PlacedWidget[] {
  const widgets = stored.widgets ?? from[stored.template ?? startingTemplate(role)];
  return widgets.filter((widget): widget is PlacedWidget => (known as string[]).includes(widget.key));
}

/** What to keep of a layout: the template's name alone while it is the same as one, so that it follows the template. */
export function toStore(widgets: PlacedWidget[], from: Templates = templates): StoredLayout {
  const template = (Object.keys(from) as TemplateName[]).find((name) => sameLayout(from[name], widgets));
  return template ? { template, widgets: null } : { template: null, widgets };
}

/** Whether two layouts hold the same widgets in the same order and widths. */
export function sameLayout(one: PlacedWidget[], other: PlacedWidget[]): boolean {
  return one.length === other.length && one.every(({ key, width }, i) => key === other[i].key && width === other[i].width);
}
