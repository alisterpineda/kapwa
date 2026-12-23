import { decomposeDate, formatDate, hasDay } from '../core/dates';
import { joinedList, label, unnamedPersonName } from '../core/labels';
import { IssueKind, IssueView } from '../core/models';
import { recordKinds } from '../core/record-kinds';
import { joinKnown } from '../persons/person-lines';

/** What each kind of issue is called where one is picked, in the order the list sorts them. */
export const issueKindLabels: Record<IssueKind, string> = {
  fact_before_birth: 'Dated before birth',
  fact_after_death: 'Dated after death',
  parent_not_older: 'Parent not older than child',
  born_after_parent_death: 'Born after a parent’s death',
  duplicate_relationship: 'Relationship recorded twice',
  parent_child_loop: 'Parent-child loop',
  duplicate_citation: 'Citation loaded twice',
  duplicate_couple_fact: 'Couple recorded twice',
  shared_external_id: 'External ID shared by several people',
  citation_about_living: 'Citation about a living person',
  note_about_living: 'Research note about a living person',
  photo_original: 'Original of a living person’s photo',
  living_name_in_text: 'Living person named in text',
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

/** The citation an issue names beside its own record, by its title and where in its source it is, if it still exists. */
function otherCitation(issue: IssueView): string {
  const at = issue.records.findIndex((r) => r.type === 'citation' && r.id !== issue.record.id);
  const other = issue.untrusted.records[at];
  return joinKnown([other.title, other.locator], ' ') || 'another citation';
}

/** The value of the external ID that an issue's people share, or nothing if it has been removed since. */
function sharedValue(issue: IssueView): string | null {
  return issue.untrusted.records[issue.records.findIndex((r) => r.type === 'external_id')]?.title ?? null;
}

/** What is wrong, in a sentence. */
export function issueProblem(issue: IssueView): string {
  const names = issue.untrusted.people.map((name) => name || unnamedPersonName);
  const living = names.length > 1 ? 'living people' : 'a living person';
  const people = joinedList(names);
  const date = formatDate(issue.date ?? '');
  const other = formatDate(issue.otherDate ?? '');

  switch (issue.kind) {
    case 'fact_before_birth':
      return `${label(issue.factType)} ${date} is before birth ${other}`;
    case 'fact_after_death':
      return `${label(issue.factType)} ${date} is after death ${other}`;
    case 'parent_not_older':
      return `Parent ${people}, born ${date}, is not older than this child, born ${other}`;
    case 'born_after_parent_death':
      return `Born ${date}, after the death of ${people} ${whenWords(issue.otherDate ?? '')}`;
    case 'duplicate_relationship':
      return `${people} is recorded as a parent twice`;
    case 'parent_child_loop':
      return `Is their own ancestor, through ${people}`;
    case 'duplicate_citation':
      return `Also loaded as ${otherCitation(issue)}`;
    case 'duplicate_couple_fact':
      return `${label(issue.factType)} with ${people} is recorded twice`;
    case 'shared_external_id':
      return joinKnown(['Shares the', label(issue.detail), 'ID', sharedValue(issue), 'with', people], ' ');
    case 'citation_about_living':
      return issue.detail === 'backs' ? `Backs a fact or relationship of ${living}: ${people}` : `Names ${living}: ${people}`;
    case 'note_about_living':
      return `Links to ${living}: ${people}`;
    case 'photo_original':
      return `Holds the original photo of ${living}: ${people}`;
    case 'living_name_in_text':
      // The name is not repeated: the record's own page shows the text.
      return `${textNames[issue.detail ?? 'text']} ${living}`;
  }
}

const recordPages = {
  person: recordKinds.persons,
  place: recordKinds.places,
  source: recordKinds.sources,
  citation: recordKinds.citations,
  repository: recordKinds.repositories,
  research_note: recordKinds.researchNotes,
};

/** The record an issue is about: what it is and what it is called, and the list page its own page sits under. */
export function issueRecord(issue: IssueView): { text: string; path: string } {
  const { record, locator } = issue.untrusted;
  const type = issue.record.type;
  const name = joinKnown([record, locator], ' ') || (type === 'person' ? unnamedPersonName : '');
  return { text: joinKnown([label(type), name], ' · '), path: recordPages[type].path };
}
