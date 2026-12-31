import { PlacedWidget, Templates, WidgetKey, homeWidgets, layoutOf, startingTemplate, templates as finished, toStore } from './widgets';

const research: PlacedWidget[] = [
  { key: 'open-memos', width: 2 },
  { key: 'surnames', width: 1 },
  { key: 'recent-people', width: 3 },
];
const family: PlacedWidget[] = [
  { key: 'family', width: 3 },
  { key: 'surnames', width: 1 },
  { key: 'recent-people', width: 2 },
];
const templates: Templates = { research, family };
const known: WidgetKey[] = ['open-memos', 'surnames', 'recent-people', 'family'];
const nothing = { template: null, widgets: null };

describe('home layouts', () => {
  it('follows a template until the layout differs from it', () => {
    expect(['admin', 'editor', 'viewer', 'guest', 'none', undefined].map((role) => startingTemplate(role as never))).toEqual([
      'research',
      'research',
      'family',
      'family',
      'family',
      'family',
    ]);
    expect(layoutOf(nothing, 'editor', templates, known)).toEqual(research);
    expect(layoutOf(nothing, 'viewer', templates, known)).toEqual(family);
    expect(layoutOf({ template: 'research', widgets: null }, 'guest', templates, known)).toEqual(research);

    expect(toStore([...research], templates)).toEqual({ template: 'research', widgets: null });
    expect(toStore([...family], templates)).toEqual({ template: 'family', widgets: null });
    const wider = research.map((widget) => (widget.key === 'surnames' ? { ...widget, width: 2 as const } : widget));
    const reordered = [research[1], research[0], research[2]];
    for (const own of [wider, reordered, research.slice(1), []]) {
      const stored = toStore(own, templates);
      expect(stored).toEqual({ template: null, widgets: own });
      expect(layoutOf(stored, 'viewer', templates, known)).toEqual(own);
    }
  });

  it('drops a widget the app does not know and keeps the order of the rest', () => {
    const widgets = [
      { key: 'recent-people', width: 1 },
      { key: 'from-a-newer-app', width: 2 },
      { key: 'surnames', width: 3 },
    ];
    expect(layoutOf({ template: null, widgets }, 'editor', templates, known)).toEqual([widgets[0], widgets[2]]);
  });

  it('holds the finished templates', () => {
    const placed = (widgets: PlacedWidget[]) => widgets.map(({ key, width }) => [key, width]);
    expect(placed(finished.research)).toEqual([
      ['continue', 2],
      ['loose-ends', 1],
      ['latest-changes', 2],
      ['open-memos', 1],
      ['pinned', 1],
      ['on-this-day', 2],
    ]);
    expect(placed(finished.family)).toEqual([
      ['family', 3],
      ['someone-to-meet', 1],
      ['on-this-day', 1],
      ['how-related', 1],
      ['surnames', 1],
      ['recent-people', 2],
    ]);
    const every: WidgetKey[] = [
      'continue',
      'loose-ends',
      'latest-changes',
      'open-memos',
      'pinned',
      'on-this-day',
      'family',
      'someone-to-meet',
      'how-related',
      'surnames',
      'recent-citations',
      'recent-people',
    ];
    expect(Object.keys(homeWidgets)).toEqual(every);
  });
});
