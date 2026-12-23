import { decomposeDate, formatDate, hasDay, normalizeText } from '../core/dates';
import { label, listSeparator, unnamedPersonName } from '../core/labels';
import { IssueCategory, IssueKind, IssueView } from '../core/models';
import { recordKinds } from '../core/record-kinds';
import { joinKnown } from '../persons/person-lines';

/** What each category of issues is called, in the order the list sorts them. */
export const issueCategoryLabels: Record<IssueCategory, string> = {
  privacy: 'Privacy',
  data: 'Data',
};

/** What each kind of issue is called where one is picked, in the order the list sorts them. */
export const issueKindLabels: Record<IssueKind, string> = {
  citation_about_living: 'Citation about a living person',
  note_about_living: 'Research note about a living person',
  photo_original: 'Original of a living person’s photo',
  living_name_in_text: 'Living person named in text',
  fact_before_birth: 'Dated before birth',
  fact_after_death: 'Dated after death',
  parent_not_older: 'Parent not older than child',
  born_after_parent_death: 'Born after a parent’s death',
  duplicate_relationship: 'Relationship recorded twice',
  parent_child_loop: 'Parent-child loop',
  duplicate_citation: 'Citation loaded twice',
  duplicate_couple_fact: 'Couple recorded twice',
  shared_external_id: 'External ID shared by several people',
  possible_duplicate_people: 'Possible duplicate people',
};

// How a sentence starts for each text that can write a living person's name.
const textNames: Record<string, string> = {
  title: 'Title names',
  notes: 'Notes name',
  text: 'Text names',
  file_name: 'File name names',
};

/** A date as it follows an event in a sentence: in a year or month, on a day, or as a qualified date already reads. */
function whenWords(date: string): string {
  const words = formatDate(date);
  if (hasDay(date)) {
    return `on ${words}`;
  }
  return decomposeDate(date).qualifier === 'exact' ? `in ${words}` : words;
}

const recordPages = {
  person: recordKinds.persons,
  place: recordKinds.places,
  source: recordKinds.sources,
  citation: recordKinds.citations,
  repository: recordKinds.repositories,
  research_note: recordKinds.researchNotes,
};

/** A piece of an issue's sentence: text, which leads to a record's page when it names one. */
export interface SentencePart {
  text: string;
  link?: string;
}

/** The people an issue involves beside `here`, each by name and linked, in the order of their names, then IDs. */
function otherPeople(issue: IssueView, here: IssueView['record']): SentencePart[] {
  return issue.records
    .flatMap((record, at) =>
      record.type === 'person' && !(here.type === 'person' && here.id === record.id)
        ? [{ id: record.id, name: issue.untrusted.records[at].title ?? '' }]
        : [],
    )
    .map((person) => ({ ...person, key: normalizeText(person.name) }))
    .sort((a, b) => compare(a.key, b.key) || compare(a.id, b.id))
    .map(({ id, name }) => ({ text: name || unnamedPersonName, link: `${recordPages.person.path}/${id}` }));
}

// By code units, as the server orders them.
function compare(a: string, b: string): number {
  return a < b ? -1 : a > b ? 1 : 0;
}

/** The parts as a sentence lists them, each still a part of its own. */
function listed(parts: SentencePart[]): SentencePart[] {
  return parts.flatMap((part, at) => (at === 0 ? [part] : [{ text: listSeparator(at, parts.length) }, part]));
}

function livingWords(count: number): string {
  return count > 1 ? 'living people' : 'a living person';
}

/** How the sentence about living people named in a text starts, before their names: "Title names a living person". */
function textNamesLiving(issue: IssueView, count: number): string {
  return `${textNames[issue.detail ?? 'text']} ${livingWords(count)}`;
}

/**
 * The citation an issue names beside `here`, by its title and where in its source it is. One deleted since the check has
 * neither, and nothing to link.
 */
function otherCitation(issue: IssueView, here: IssueView['record']): SentencePart {
  const at = issue.records.findIndex((r) => r.type === 'citation' && r.id !== here.id);
  const other = issue.untrusted.records[at];
  const name = joinKnown([other.title, other.locator], ' ');
  return name ? { text: name, link: `${recordPages.citation.path}/${issue.records[at].id}` } : { text: 'another citation' };
}

/** The value of the external ID that an issue's people share, or nothing if it has been removed since. */
function sharedValue(issue: IssueView): string | null {
  return issue.untrusted.records[issue.records.findIndex((r) => r.type === 'external_id')]?.title ?? null;
}

/**
 * What is wrong, in a sentence worded from the side of `here`, the record whose page shows it. The other records it names
 * are linked, and `here` is never one of them.
 */
export function issueSentence(issue: IssueView, here: IssueView['record']): SentencePart[] {
  const others = otherPeople(issue, here);
  const people = listed(others);
  const living = livingWords(others.length);
  const own = here.type === issue.record.type && here.id === issue.record.id;
  const date = formatDate(issue.date ?? '');
  const other = formatDate(issue.otherDate ?? '');
  const say = (...parts: (string | SentencePart | SentencePart[])[]): SentencePart[] =>
    parts.flatMap((part) => (typeof part === 'string' ? [{ text: part }] : part));

  switch (issue.kind) {
    case 'fact_before_birth':
      return say(`${label(issue.factType)} ${date} is before birth ${other}`);
    case 'fact_after_death':
      return say(`${label(issue.factType)} ${date} is after death ${other}`);
    // The dates are the parent's birth and then the child's.
    case 'parent_not_older':
      return own
        ? say('Parent ', people, `, born ${date}, is not older than this child, born ${other}`)
        : say('Child ', people, `, born ${other}, is not younger than this parent, born ${date}`);
    // The dates are the child's birth and then the parent's death.
    case 'born_after_parent_death':
      return own
        ? say(`Born ${date}, after the death of `, people, ` ${whenWords(issue.otherDate ?? '')}`)
        : say('Child ', people, ` was born ${whenWords(issue.date ?? '')}, after this parent’s death ${whenWords(issue.otherDate ?? '')}`);
    case 'duplicate_relationship':
      return say(people, ` is recorded as a ${own ? 'parent' : 'child'} twice`);
    case 'parent_child_loop':
      return say('Is their own ancestor, through ', people);
    case 'duplicate_citation':
      return say('Also loaded as ', otherCitation(issue, here));
    case 'duplicate_couple_fact':
      return say(`${label(issue.factType)} with `, people, ' is recorded twice');
    case 'shared_external_id':
      return say(`${joinKnown(['Shares the', label(issue.detail), 'ID', sharedValue(issue)], ' ')} with `, people);
    case 'possible_duplicate_people':
      return say('May be the same person as ', people);
    case 'citation_about_living':
      return say(issue.detail === 'backs' ? `Backs a fact or relationship of ${living}: ` : `Names ${living}: `, people);
    case 'note_about_living':
      return say(`Links to ${living}: `, people);
    case 'photo_original':
      return say(`Holds the original photo of ${living}: `, people);
    case 'living_name_in_text':
      return say(`${textNamesLiving(issue, others.length)}: `, people);
  }
}

/** What is wrong, in a sentence, as the list of issues says it: from the side of the record the issue is about. */
export function issueProblem(issue: IssueView): string {
  // The list does not repeat a living person's name that a text writes: the record's own page shows the text.
  if (issue.kind === 'living_name_in_text') {
    return textNamesLiving(issue, otherPeople(issue, issue.record).length);
  }
  return issueSentence(issue, issue.record)
    .map((part) => part.text)
    .join('');
}

/** The record an issue is about: what it is and what it is called, and the list page its own page sits under. */
export function issueRecord(issue: IssueView): { text: string; path: string } {
  const { record, locator } = issue.untrusted;
  const type = issue.record.type;
  const name = joinKnown([record, locator], ' ') || (type === 'person' ? unnamedPersonName : '');
  return { text: joinKnown([label(type), name], ' · '), path: recordPages[type].path };
}
