import { CitationView, CitedView } from '../core/models';
import {
  FactLine,
  NameRow,
  alreadyCitedFactMessage,
  emptyFact,
  emptyForm,
  emptyName,
  emptyRepositoryRow,
  factGroups,
  factKey,
  formFromCitation,
  noRepositoryMessage,
  nextCitationForm,
  problems,
  toSaveRequest,
  withPlacesCreated,
  withStoredTextFrom,
} from './citation-form';
import { firstValueFrom, of } from 'rxjs';
import { PlaceChoice, existingPlace } from '../edit/place-choice';
import { draftKey, readDraft, saveDraft } from './citation-draft';

function name(key: number, nameAsWritten: string, link: NameRow['link'], removed = false): NameRow {
  return { ...emptyName(key), nameAsWritten, link, personId: link === 'person' ? `p${key}` : null, removed };
}

describe('citation form', () => {
  it('groups stored facts by their people, shared facts first, then in the order of the names', () => {
    const rows = ['Antonio Alagon', 'Aleja Ramasola', 'Eleuterio Alagon'].map((personName, i) => ({
      ...name(i, personName, 'person'),
      personName,
    }));
    const ids: Record<string, string> = { 'Antonio Alagon': 'p0', 'Aleja Ramasola': 'p1', 'Eleuterio Alagon': 'p2', 'Geronimo Sofranco': 'p9' };
    const stored = (key: number, type: string, personNames: string[], deleted: FactLine['deleted'] = null): FactLine => ({
      ...emptyFact(key, type),
      citationLinkId: `l${key}`,
      citedPersons: personNames.map((n) => ({ personId: ids[n], name: n })),
      deleted,
    });
    const residenceAleja = stored(1, 'residence', ['Aleja Ramasola']);
    const birth = stored(2, 'birth', ['Eleuterio Alagon']);
    const marriage = stored(3, 'marriage', ['Antonio Alagon', 'Aleja Ramasola']);
    const residenceAntonio = stored(4, 'residence', ['Antonio Alagon']);
    const occupation = stored(5, 'occupation', ['Geronimo Sofranco']);
    const deleted = stored(6, 'birth', [], 'fact');
    const baptism = emptyFact(7, 'baptism');
    const lines = [residenceAleja, birth, marriage, residenceAntonio, occupation, deleted, baptism];

    expect(factGroups(lines, rows)).toEqual([
      { heading: 'Antonio Alagon and Aleja Ramasola', lines: [marriage] },
      { heading: 'Antonio Alagon', lines: [residenceAntonio] },
      { heading: 'Aleja Ramasola', lines: [residenceAleja] },
      { heading: 'Eleuterio Alagon', lines: [birth] },
      { heading: 'Geronimo Sofranco', lines: [occupation] },
      { heading: 'No one yet', lines: [deleted] },
    ]);
  });

  it('keeps apart the facts of two people of one name, and orders them by the rows linked to each', () => {
    const rows = [
      { ...name(0, 'Juan Cruz', 'none'), personId: 'son', link: 'person' as const, personName: 'Juan Cruz' },
      { ...name(1, 'Juan Cruz', 'none'), personId: 'father', link: 'person' as const, personName: 'Juan Cruz' },
    ];
    const stored = (key: number, type: string, personIds: string[], personNames: string[]): FactLine => ({
      ...emptyFact(key, type),
      citationLinkId: `l${key}`,
      citedPersons: personIds.map((personId, i) => ({ personId, name: personNames[i] })),
    });
    const fatherOccupation = stored(1, 'occupation', ['father'], ['Juan Cruz']);
    const sonBirth = stored(2, 'birth', ['son'], ['Juan Cruz']);
    const fatherResidence = stored(3, 'residence', ['father'], ['Juan Cruz']);
    const unnamedA = stored(4, 'death', ['a'], ['Unnamed person']);
    const unnamedB = stored(5, 'death', ['b'], ['Unnamed person']);
    // Two people of one name in a marriage are still two people.
    const marriage = stored(6, 'marriage', ['x', 'y'], ['Maria Santos', 'Maria Santos']);

    expect(factGroups([fatherOccupation, sonBirth, fatherResidence, unnamedA, unnamedB, marriage], rows)).toEqual([
      { heading: 'Maria Santos and Maria Santos', lines: [marriage] },
      { heading: 'Juan Cruz', lines: [sonBirth] },
      { heading: 'Juan Cruz', lines: [fatherOccupation, fatherResidence] },
      { heading: 'Unnamed person', lines: [unnamedA] },
      { heading: 'Unnamed person', lines: [unnamedB] },
    ]);
  });

  it('heads a stored fact about a person with no name as written as an unnamed person', () => {
    const cite: CitedView = {
      citationLinkId: 'l1',
      position: 0,
      targetType: 'fact',
      targetId: 'f1',
      factOrRelationshipType: 'birth',
      targetDeleted: false,
      persons: [{ personId: 'p1', sex: null, untrusted: { nameAsWritten: null } }],
      fact: { untrusted: { value: null }, participants: [], date: null, place: null },
    };
    const view = {
      id: 'c1',
      version: 1,
      source: { id: 's1', untrusted: { title: 'Baptisms' } },
      untrusted: { locator: null, notes: null },
      repositories: [],
      media: [],
      names: [],
      cites: [cite],
    } as unknown as CitationView;
    const form = formFromCitation(view);
    expect(factGroups(form.facts, form.names).map((group) => group.heading)).toEqual(['Unnamed person']);
  });

  it('refuses a new line that points at a fact another line still cites, and lets it once that line is removed', () => {
    const names = [name(0, 'Antonio Alagon', 'person')];
    const stored: FactLine = { ...emptyFact(0, 'birth'), citationLinkId: 'l1', targetId: 'f1', citedByCount: 1 };
    const fresh: FactLine = { ...emptyFact(1, 'birth'), people: [0], existingFactId: 'f1' };
    const form = { ...emptyForm(), names, facts: [stored, fresh] };
    expect(problems(form)[factKey(fresh)]).toBe(alreadyCitedFactMessage);
    expect(problems(form)[factKey(stored)]).toBeUndefined();

    const removed = { ...form, facts: [{ ...stored, removal: 'asking' as const }, fresh] };
    expect(problems(removed)[factKey(fresh)]).toBeUndefined();
  });

  it('has no problem with no place in the source and no repository rows, and blocks a repository typed but not chosen', () => {
    const base = { ...emptyForm(), source: { ...emptyForm().source, mode: 'existing' as const, id: 's1', title: 'Libro' } };
    expect(problems(base)).toEqual({});
    const typed = { ...emptyRepositoryRow(0), repositoryName: 'Parish arch' };
    const withRow = (row: typeof typed) => ({ ...base, locator: { ...base.locator, repositories: [row] } });
    expect(problems(withRow(typed))['repositories']).toBe(noRepositoryMessage);
    expect(problems(withRow({ ...typed, chosen: true }))).toEqual({});
    expect(problems(withRow(emptyRepositoryRow(0)))).toEqual({});
  });

  it('saves the place in the source and each repository row, and a new source without holdings of its own', () => {
    const form = {
      ...emptyForm(),
      source: { ...emptyForm().source, mode: 'new' as const, title: 'Libro de bautismos', notes: 'Damaged' },
      locator: {
        ...emptyForm().locator,
        locator: ' f. 84, no. 461 ',
        repositories: [
          { ...emptyRepositoryRow(0), repositoryId: 'r1', repositoryName: 'FamilySearch', chosen: true, locator: 'film 7, image 12', url: 'https://example.org/1' },
          { ...emptyRepositoryRow(1), repositoryName: 'Parish B', chosen: true },
          { ...emptyRepositoryRow(2), repositoryName: 'typed only' },
          emptyRepositoryRow(3),
        ],
      },
    };
    const request = toSaveRequest(form);
    expect(request.source).toEqual({ title: 'Libro de bautismos', notes: 'Damaged' });
    expect(request.citation).toEqual({
      locator: 'f. 84, no. 461',
      repositories: [
        { repositoryId: 'r1', locator: 'film 7, image 12', url: 'https://example.org/1' },
        { repositoryName: 'Parish B' },
      ],
    });
  });

  it('sends the copies of a stored citation only when its rows changed, each stored copy by its ID', () => {
    const view = {
      id: 'c1',
      version: 1,
      source: { id: 's1', untrusted: { title: 'Baptisms' } },
      untrusted: { locator: 'f. 84', notes: null },
      repositories: [
        { id: 'h1', holdingId: 'hd1', repositoryId: 'r1', untrusted: { repositoryName: 'FamilySearch', locator: 'image 3', url: null, holdingUrl: null } },
        { id: 'h2', holdingId: 'hd2', repositoryId: 'r2', untrusted: { repositoryName: 'Parish B', locator: null, url: null, holdingUrl: null } },
      ],
      media: [{ mediaId: 'm1', citationHoldingId: 'h1' }, { mediaId: 'm2', citationHoldingId: 'h1' }, { mediaId: 'm3', citationHoldingId: null }],
      names: [],
      cites: [],
    } as unknown as CitationView;
    const loaded = formFromCitation(view);
    expect(loaded.locator.repositories.map((row) => [row.id, row.imageCount])).toEqual([['h1', 2], ['h2', 0]]);
    const unchanged = toSaveRequest(loaded, loaded);
    expect(unchanged.citation).toEqual({ locator: 'f. 84' });
    expect(unchanged.remove).toBeUndefined();

    const [first, second] = loaded.locator.repositories;
    const changed = { ...loaded, locator: { ...loaded.locator, repositories: [{ ...second, locator: 'image 9' }] } };
    expect(first.imageCount).toBe(2);
    const saved = toSaveRequest(changed, loaded);
    expect(saved.citation.repositories).toEqual([{ id: 'h2', repositoryId: 'r2', locator: 'image 9' }]);
    expect(saved.remove).toEqual({ citationHoldingIds: ['h1'] });
  });

  it('sends the source of a stored citation only when it was changed, by its ID or as a new one', () => {
    const view = {
      id: 'c1',
      source: { id: 's1', untrusted: { title: 'Register' } },
      untrusted: { locator: 'f. 84', notes: null },
      repositories: [],
      media: [],
      names: [],
      cites: [],
    } as unknown as CitationView;
    const loaded = formFromCitation(view);
    const untouched = toSaveRequest(loaded, loaded);
    expect(untouched.sourceId).toBeUndefined();
    expect(untouched.source).toBeUndefined();

    const picked = toSaveRequest({ ...loaded, source: { mode: 'existing', id: 's2', title: 'Marriages', notes: '' } }, loaded);
    expect(picked.sourceId).toBe('s2');
    expect(picked.source).toBeUndefined();

    const made = toSaveRequest({ ...loaded, source: { mode: 'new', id: null, title: ' Burials ', notes: 'Bound.' } }, loaded);
    expect(made.source).toEqual({ title: 'Burials', notes: 'Bound.' });
    expect(made.sourceId).toBeUndefined();
  });

  it('the next citation raises the last number of the place in the source and keeps the rows without their links', () => {
    const saved = (locator: string) => ({
      ...emptyForm(),
      source: { ...emptyForm().source, mode: 'new' as const, title: 'Libro' },
      locator: {
        ...emptyForm().locator,
        locator,
        date: '1917-10-14',
        notes: 'Faded',
        repositories: [
          {
            ...emptyRepositoryRow(3),
            id: 'h1',
            repositoryId: 'r1',
            repositoryName: 'FamilySearch',
            chosen: true,
            locator: 'film 7, image 12',
            url: 'https://example.org/1',
            imageCount: 1,
          },
        ],
      },
    });

    expect(nextCitationForm(saved('bk. 2, f. 9v, no. 099'), 's2').locator.locator).toBe('bk. 2, f. 9v, no. 100');
    expect(nextCitationForm(saved('f. 23'), 's2').locator.locator).toBe('f. 24');
    expect(nextCitationForm(saved('Libro primero'), 's2').locator.locator).toBe('Libro primero');

    const next = nextCitationForm(saved('f. 84, no. 461'), 's2');
    expect(next.source).toMatchObject({ mode: 'existing', id: 's2', title: 'Libro' });
    expect(next.locator).toEqual({
      locator: 'f. 84, no. 462',
      date: '',
      notes: '',
      repositories: [{ ...emptyRepositoryRow(0), repositoryId: 'r1', repositoryName: 'FamilySearch', chosen: true, locator: 'film 7, image 12' }],
    });
  });

  describe('new places on fact lines', () => {
    const tinago: PlaceChoice = { kind: 'new', parentPlaceId: 'pl1', parentNames: ['Jandig'], names: ['Tinago'] };
    const line = (key: number, type: string, place: PlaceChoice | null, patch: Partial<FactLine> = {}): FactLine => ({ ...emptyFact(key, type), place, ...patch });

    it('creates each new place once, for the lines that will be saved, and puts it on every line that chose it', async () => {
      const created: [string[], string | null][] = [];
      const create = (names: string[], parent: string | null) => {
        created.push([names, parent]);
        return of({ id: `new-${created.length}` });
      };
      const form = {
        ...emptyForm(),
        facts: [
          line(0, 'residence', tinago),
          line(1, 'birth', { ...tinago }),
          line(2, 'residence', { ...tinago, names: ['Ubay'] }, { removal: 'asking' }),
          line(3, 'occupation', { ...tinago, names: ['Loon'] }),
          line(4, 'death', existingPlace('pl2', 'Maribojoc')),
        ],
      };
      const ready = await firstValueFrom(withPlacesCreated(form, create));
      expect(created).toEqual([[['Tinago'], 'pl1']]);
      expect(ready.facts.map((l) => l.place)).toEqual([
        existingPlace('new-1', 'Tinago', ['Jandig']),
        existingPlace('new-1', 'Tinago', ['Jandig']),
        form.facts[2].place,
        form.facts[3].place,
        existingPlace('pl2', 'Maribojoc'),
      ]);
    });

    it('gives the same form when no line chose a new place', async () => {
      const form = { ...emptyForm(), facts: [line(0, 'residence', existingPlace('pl2', 'Maribojoc'))] };
      expect(await firstValueFrom(withPlacesCreated(form, () => of({ id: 'x' })))).toBe(form);
    });

    it('keeps a line\'s choice of an existing place in a draft', () => {
      const key = draftKey('draft-places');
      const current = { ...emptyForm(), facts: [line(0, 'residence', existingPlace('pl2', 'Maribojoc'))] };
      saveDraft(key, current);
      expect(readDraft(key)!.form.facts[0].place).toEqual(existingPlace('pl2', 'Maribojoc'));
    });
  });

  it('sends only the translations that are new, changed or said to still match, and removes the ones taken away', () => {
    const translation = (id: string, language: string, languageName: string, transcriptionChanged: boolean) => ({
      id,
      language,
      languageName,
      transcriptionChanged,
      untrusted: { text: `${language} text` },
    });
    const view = {
      id: 'c1',
      version: 1,
      source: { id: 's1', untrusted: { title: 'Baptisms' } },
      untrusted: { locator: 'f. 84', notes: null, transcription: '  Die 3 Maii\nbaptizavi ' },
      translations: [translation('t3', 'la', 'Latin', false), translation('t2', 'es', 'Spanish', true), translation('t1', 'en', 'English', false)],
      repositories: [],
      media: [],
      names: [],
      cites: [],
    } as unknown as CitationView;
    const loaded = formFromCitation(view);
    expect(loaded.text.translations.map((row) => row.language)).toEqual(['en', 'es', 'la']);

    const untouched = toSaveRequest(loaded, loaded);
    expect(untouched.citation.transcription).toBe('  Die 3 Maii\nbaptizavi ');
    expect(untouched.citation.translations).toBeUndefined();
    expect(untouched.remove).toBeUndefined();

    const [en, es] = loaded.text.translations;
    const edited = {
      ...loaded,
      text: {
        ...loaded.text,
        translations: [
          { ...en, text: 'Edited ' },
          { ...es, stillMatches: true },
          { key: 5, language: 'tl', languageName: 'Tagalog', text: 'Bago', changed: false, stillMatches: false },
        ],
      },
    };
    expect(problems(edited)).toEqual({});
    const saved = toSaveRequest(edited, loaded);
    expect(saved.citation.transcription).toBe('  Die 3 Maii\nbaptizavi ');
    expect(saved.citation.translations).toEqual([
      { language: 'en', text: 'Edited ' },
      { language: 'es', text: 'es text' },
      { language: 'tl', text: 'Bago' },
    ]);
    expect(saved.remove).toEqual({ translationLanguages: ['la'] });

    expect(problems({ ...loaded, text: { ...loaded.text, transcription: ' \n ' } })['text:transcription']).toBe('A translation needs a transcription.');
    expect(problems({ ...loaded, text: { ...loaded.text, translations: [{ ...en, text: '  ' }] } })['text:en']).toBe('Write the translation or remove it.');
    expect(problems({ ...emptyForm(), text: { transcription: ' ', translations: [] } })['text:transcription']).toBeUndefined();

    const draft = { ...loaded, text: { ...loaded.text, translations: [{ ...en, changed: false }] } };
    const restored = withStoredTextFrom(draft, loaded);
    expect(restored.text.translations.map((row) => [row.language, row.changed])).toEqual([['en', false], ['es', true], ['la', false]]);
    expect(toSaveRequest(restored, loaded).remove).toBeUndefined();
    const withEn = withStoredTextFrom({ ...draft, text: { ...draft.text, translations: [{ ...en, changed: false }] } }, { ...loaded, text: { ...loaded.text, translations: [{ ...en, changed: true }, es] } });
    expect(withEn.text.translations.map((row) => [row.language, row.changed])).toEqual([['en', true], ['es', true]]);
  });
});
