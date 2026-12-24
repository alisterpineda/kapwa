import { PlaceTableItem, PlaceTableResult } from '../core/models';
import { clearOverlays, findButton, openMenuFrom, typeInto } from '../testing/dialog';
import { address, openListPage } from '../testing/list-page';
import { placesColumnsKey } from './places.page';

const place = (id: string, name: string, more: Partial<PlaceTableItem> = {}): PlaceTableItem => ({
  id,
  parentPlaceId: 'p0',
  factCount: 3,
  personCount: 2,
  childCount: 1,
  addedAt: '2026-12-01T10:00:00Z',
  untrusted: { name, parentPath: 'Bohol, Philippines', writtenAs: null },
  ...more,
});

const page = (results: PlaceTableItem[], more: Partial<PlaceTableResult> = {}): PlaceTableResult => ({
  results,
  total: results.length,
  page: 1,
  pageSize: 50,
  ...more,
});

const headers = (root: HTMLElement) => Array.from(root.querySelectorAll('.places th')).map((th) => th.textContent!.trim());
const names = (root: HTMLElement) => Array.from(root.querySelectorAll('.places tbody a')).map((a) => a.textContent!.trim());
const openPlacesPage = (url: string, role = 'editor') => openListPage<PlaceTableResult>(url, '/api/places/list', role);

describe('PlacesPage', () => {
  beforeEach(() => localStorage.removeItem(placesColumnsKey));
  afterEach(() => clearOverlays());

  it('lists newest places first with default columns and alternative name note', async () => {
    const { root, answer } = await openPlacesPage('/places');
    const params = await answer(page([place('pl1', 'Maribojoc', { untrusted: { name: 'Maribojoc', parentPath: 'Bohol', writtenAs: 'Malabohoc' } })]));
    expect(params).toEqual({ pageSize: '50' });
    expect(headers(root)).toEqual(['Name', 'Inside', 'Facts', 'People', 'Places within']);
    expect(names(root)).toEqual(['Maribojoc']);
    expect(root.querySelector('.also-written')?.textContent?.trim()).toBe('also written Malabohoc');
    expect(root.querySelector('.range')?.textContent?.trim()).toBe('1–1 of 1 place');
  });

  it('searches, sorts and toggles columns', async () => {
    const { harness, root, answer } = await openPlacesPage('/places');
    await answer(page([place('pl1', 'Maribojoc')]));

    const box = root.querySelector('#places-search') as HTMLInputElement;
    typeInto('#places-search', 'bohol');
    box.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', bubbles: true }));
    expect(await answer(page([]))).toEqual({ q: 'bohol', pageSize: '50' });
    expect(root.textContent).toContain('No places match');

    findButton(root, 'Clear search and filters')!.click();
    expect(await answer(page([place('pl1', 'Maribojoc')]))).toEqual({ pageSize: '50' });

    findButton(root, 'Facts')!.click();
    expect(await answer(page([place('pl1', 'Maribojoc')]))).toEqual({ sort: 'facts', pageSize: '50' });
    expect(address()).toEqual({ sort: 'facts' });

    openMenuFrom(findButton(root, 'Columns')!);
    findButton(document.body, 'Added')!.click();
    harness.detectChanges();
    expect(headers(root)).toContain('Added');
  });
});
