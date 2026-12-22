import { CitationView } from '../core/models';
import {
  CitationForm,
  FactLine,
  FamilyLine,
  NameRow,
  alreadyCitedFactMessage,
  alreadyStatedMessage,
  emptyFact, emptyFamily,
  emptyForm,
  emptyName,
  emptyRepositoryRow,
  emptyStoredRelationship,
  factKey,
  familyKey,
  formFromCitation,
  namedPeople,
  noRepositoryMessage,
  nextCitationForm,
  problems,
  rowName,
  toSaveRequest,
  withPlacesCreated,
  withTiesLinked,
  withUnlinked,
  withStoredCitesFrom,
  withStoredTextFrom,
} from './citation-form';
import { firstValueFrom, of } from 'rxjs';
import { PlaceChoice, existingPlace } from '../edit/place-choice';
import { draftKey, readDraft, saveDraft } from './citation-draft';

function name(key: number, nameAsWritten: string, link: NameRow['link'], removed = false): NameRow {
  return { ...emptyName(key), nameAsWritten, link, personId: link === 'person' ? `p${key}` : null, removed };
}

describe('citation form', () => {
  it('refuses a new line that points at a fact another line still cites, and lets it once that line is removed', () => {
    const names = [name(0, 'Antonio Alagon', 'person')];
    const stored: FactLine = { ...emptyFact(0, 'birth'), citationLinkId: 'l1', targetId: 'f1', citedByCount: 1 };
    const fresh: FactLine = { ...emptyFact(1, 'birth'), people: [0], existingFactId: 'f1' };
    const form = { ...emptyForm(), names, facts: [stored, fresh] };
    expect(problems(form)[factKey(fresh)]).toBe(alreadyCitedFactMessage);
    expect(problems(form)[factKey(stored)]).toBeUndefined();

    const unlinked = { ...form, facts: [{ ...stored, unlinked: true }, fresh] };
    expect(problems(unlinked)[factKey(fresh)]).toBeUndefined();
  });

  it('lets two relationships between the same two people be cited, each once, and no new line for their pair', () => {
    const names = [name(0, 'Antonio Alagon', 'person'), name(1, 'Eleuterio Alagon', 'person')];
    const stored = { ...emptyStoredRelationship(), citationLinkId: 'l1', relationshipId: 'r1', from: { personId: 'p0', name: 'Antonio' }, to: { personId: 'p1', name: 'Eleuterio' } };
    const line = (key: number, existingRelationshipId: string | null): FamilyLine => ({ ...emptyFamily(key), child: 1, parents: [0, -1], existingRelationshipId });
    const source = { mode: 'existing' as const, id: 's1', title: 'Libro', notes: '' };
    const form: CitationForm = { ...emptyForm(), source, names, storedRelationships: [stored], families: [line(0, 'r2')] };
    expect(problems(form)).toEqual({});
    expect(toSaveRequest(form).relationships).toEqual([{ relationshipId: 'r2' }]);
    expect(problems({ ...form, storedRelationships: [], families: [line(0, 'r1'), line(1, 'r2')] })).toEqual({});

    expect(problems({ ...form, families: [line(0, 'r1')] })[familyKey({ key: 0 })]).toBe(alreadyStatedMessage);
    expect(problems({ ...form, families: [line(0, 'r2'), line(1, 'r2')] })[familyKey({ key: 1 })]).toBe(alreadyStatedMessage);
    const written = { ...form, storedRelationships: [], families: [line(0, null), line(1, 'r2')] };
    expect(problems(written)).toEqual({ [familyKey({ key: 0 })]: alreadyStatedMessage });

    // A new line for a pair linked or cited here is not turned into a link to the pair's other relationship.
    const tie = () => ({ id: 'r3', relationshipType: 'birth', status: null });
    expect(withTiesLinked(written, 0, tie)).toBe(written);
    const cited = { ...form, families: [line(0, null)] };
    expect(withTiesLinked(cited, 0, tie)).toBe(cited);
  });

  it('sends every unlinked line by its citation link, leaving what it cites in the tree', () => {
    const line = (citationLinkId: string, targetId: string) => ({ ...emptyFact(Number(citationLinkId.slice(1)), 'baptism'), citationLinkId, targetId, citedByCount: 1 });
    const tie = { ...emptyStoredRelationship(), citationLinkId: 'l4', relationshipId: 'r1', citedByCount: 1 };
    const form: CitationForm = { ...emptyForm(), facts: [line('l1', 'f1'), line('l2', 'f2'), line('l3', 'f2')], storedRelationships: [tie] };

    const next = ['l1', 'l2', 'l4'].reduce((from, linkId) => withUnlinked(from, linkId, true), form);
    expect(toSaveRequest(next, form).remove).toEqual({ citationLinkIds: ['l1', 'l2', 'l4'] });
    const back = ['l1', 'l2', 'l4'].reduce((from, linkId) => withUnlinked(from, linkId, false), next);
    expect(back).toEqual(form);
    expect(toSaveRequest(back, form).remove).toBeUndefined();
  });

  it('drops a line linked here once the citation itself cites what it links', () => {
    const linked = (key: number, factId: string): FactLine => ({ ...emptyFact(key, 'baptism'), people: [0], existingFactId: factId });
    const family = (key: number, relationshipId: string): FamilyLine => ({ ...emptyFamily(key), existingRelationshipId: relationshipId });
    const form: CitationForm = { ...emptyForm(), facts: [linked(0, 'f1'), linked(1, 'f2')], families: [family(0, 'r1'), family(1, 'r2'), emptyFamily(2)] };
    const read: CitationForm = {
      ...emptyForm(),
      facts: [{ ...emptyFact(0, 'baptism'), citationLinkId: 'l1', targetId: 'f1' }],
      storedRelationships: [{ ...emptyStoredRelationship(), citationLinkId: 'l2', relationshipId: 'r1' }],
    };

    const merged = withStoredCitesFrom(form, read);
    expect(merged.facts.map((line) => line.existingFactId ?? line.targetId)).toEqual(['f1', 'f2']);
    expect(merged.facts.map((line) => line.citationLinkId)).toEqual(['l1', null]);
    expect(merged.families).toEqual([family(1, 'r2'), emptyFamily(2)]);
  });

  it('takes what the citation now cites into a form, keeping what was unlinked and the lines written here', () => {
    const line = (key: number, link: string, date: string): FactLine => ({ ...emptyFact(key, 'baptism'), citationLinkId: link, targetId: `f-${link}`, date });
    const tie = (link: string, status: string | null) => ({ ...emptyStoredRelationship(), citationLinkId: link, status });
    const written = { ...emptyFact(1, 'residence'), people: [0] };
    const form: CitationForm = {
      ...emptyForm(),
      facts: [{ ...line(-1, 'l1', '1917'), unlinked: true }, written],
      storedRelationships: [{ ...tie('l2', null), unlinked: true }],
    };
    const read: CitationForm = {
      ...emptyForm(),
      facts: [line(-1, 'l1', '1918'), line(-2, 'l3', '1919')],
      storedRelationships: [tie('l2', 'challenged')],
    };

    const merged = withStoredCitesFrom(form, read);
    expect(merged.facts).toEqual([{ ...line(-1, 'l1', '1918'), unlinked: true }, line(-2, 'l3', '1919'), written]);
    expect(merged.storedRelationships).toEqual([{ ...tie('l2', 'challenged'), unlinked: true }]);
  });

  it('lets a fact be about a stored row linked with no written name, which goes by the person\'s name', () => {
    const linked: NameRow = { ...emptyName(0), id: 'n1', link: 'person', personId: 'p1', personName: 'Rosa Cruz' };
    const typed: NameRow = { ...emptyName(1), link: 'person', personId: 'p2', personName: 'Juan Cruz' };
    expect(namedPeople([linked, typed])).toEqual([linked]);
    expect(rowName(linked)).toBe('Rosa Cruz');
    expect(rowName({ ...linked, nameAsWritten: 'Rosita' })).toBe('Rosita');
    expect(rowName({ ...linked, personName: 'p1' })).toBe('Unnamed person');
    expect(rowName(emptyName(2))).toBe('');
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

  it('sends that a new citation is private when its switch is on', () => {
    const form = emptyForm();
    const request = toSaveRequest({ ...form, locator: { ...form.locator, locator: 'f. 84', isPrivate: true } });
    expect(request.citation).toEqual({ locator: 'f. 84', isPrivate: true });
  });

  it('sends the copies of a stored citation only when its rows changed, each stored copy by its ID', () => {
    const view = {
      id: 'c1',
      version: 1,
      source: { id: 's1', untrusted: { title: 'Baptisms' } },
      untrusted: { locator: 'f. 84', notes: null },
      isPrivate: false,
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
      isPrivate: false,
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
          line(2, 'residence', { ...tinago, names: ['Ubay'] }, { unlinked: true }),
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
      saveDraft(key, current, false);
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
