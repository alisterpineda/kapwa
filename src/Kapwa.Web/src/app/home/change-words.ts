import { countText } from '../core/counts';
import { ChangeView, CountedRecordType, NamedRecordView } from '../core/models';
import { recordPages } from '../core/record-kinds';
import { recordName } from './kept-record';

/** A stretch of a change's line. `link` is the route it leads to, where it names a record that has a page. */
export interface ChangePart {
  text: string;
  link: string[] | null;
}

/** A change in words: its line, in parts, and under it how many of each kind it added, when the line does not say. */
export interface ChangeWords {
  line: ChangePart[];
  counts: string | null;
}

/** What one and several of each counted kind are called, in the order they are listed. */
const countNouns: [type: CountedRecordType, one: string, several?: string][] = [
  ['person', 'person', 'people'],
  ['citation', 'citation'],
  ['source', 'source'],
  ['repository', 'repository', 'repositories'],
  ['place', 'place'],
  ['memo', 'memo'],
  ['fact', 'fact'],
  ['relationship', 'relationship'],
  ['association', 'association'],
  ['possible_match', 'possible match', 'possible matches'],
  ['media', 'file'],
];

/** Who made the save and what it did, such as "You added 1 fact to Edith Pell". An app that made it is never named. */
export function changeWords(change: ChangeView): ChangeWords {
  const { action, subject, into, counts } = change;
  const who = `${change.yours ? 'You' : change.untrusted.userName}${change.throughApp ? ', through a connected app,' : ''}`;
  const total = Object.values(counts).reduce((sum, count) => sum + count, 0);

  if (action === 'merged' && subject && into) {
    return { line: [text(`${who} merged ${recordName(subject)} into `), named(into)], counts: null };
  }
  if (action === 'added' && subject && change.subjectAdded) {
    if (total === 1) {
      return { line: [text(`${who} added `), named(subject)], counts: null };
    }
    return subject.type === 'citation'
      ? { line: [text(`${who} added ${countText(total, 'record')} from `), named(subject)], counts: countsText(counts, 'citation') }
      : { line: [text(`${who} added `), named(subject)], counts: countsText(counts) };
  }
  if (action === 'removed' && subject && change.subjectDeleted) {
    return { line: [text(`${who} deleted `), named(subject)], counts: null };
  }
  if (action === 'added' || action === 'removed') {
    const did = `${who} ${action} ${countsText(counts)}`;
    return { line: subject ? [text(`${did} ${action === 'added' ? 'to' : 'from'} `), named(subject)] : [text(did)], counts: null };
  }
  return { line: subject ? [text(`${who} changed `), named(subject)] : [text(`${who} changed the tree`)], counts: null };
}

function text(words: string): ChangePart {
  return { text: words, link: null };
}

/** The record's name, leading to its page while it has one. */
function named(record: NamedRecordView): ChangePart {
  return { text: recordName(record), link: record.deleted ? null : [recordPages[record.type].path, record.id] };
}

/** How many of each kind, such as "2 facts, 1 association", beginning with `first` where it is given. */
function countsText(counts: ChangeView['counts'], first?: CountedRecordType): string {
  return countNouns
    .filter(([type]) => counts[type])
    .sort(([one], [other]) => Number(other === first) - Number(one === first))
    .map(([type, one, several]) => countText(counts[type]!, one, several))
    .join(', ');
}
