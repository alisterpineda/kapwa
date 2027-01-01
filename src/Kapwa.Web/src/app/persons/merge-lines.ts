import { countText } from '../core/counts';
import { associationPhrase, joinedList, label } from '../core/labels';
import { PersonMergePreview } from '../core/models';
import { factDate, factPlace, joinKnown, longLocator, personName } from './person-lines';

/**
 * One sentence for each tie between the two that a merge removes, relationships first, then facts, associations and
 * possible matches, each from the side of the person merged, with the tie's notes when it has some.
 */
export function tieSentences(preview: PersonMergePreview): string[] {
  const { person, removed } = preview;
  const merged = personName(person);
  const kept = personName(preview.into);
  const sentence = (tie: string, notes: string | null) =>
    `Will be removed: ${tie}.${notes ? ` Notes: "${notes}"` : ''}`;

  const relationships = removed.relationshipIds.map((id) => {
    const tie = person.relationships.find((r) => r.id === id)!;
    const marks = [tie.relationshipType === 'birth' ? null : tie.relationshipType, tie.status]
      .filter((mark): mark is string => mark !== null)
      .map((mark) => label(mark).toLowerCase());
    const bracket = marks.length > 0 ? ` (${marks.join(', ')})` : '';
    return sentence(`${merged}, ${tie.role === 'parent' ? 'parent' : 'child'} of ${kept}${bracket}`, tie.untrusted.notes);
  });
  const facts = removed.factIds.map((id) => {
    const fact = person.facts.find((f) => f.id === id)!;
    const tie = joinKnown([`${label(fact.type).toLowerCase()} of ${merged} and ${kept}`, factDate(fact), factPlace(fact)], ', ');
    return sentence(tie, fact.untrusted.notes);
  });
  const associations = removed.associationIds.map((id) => {
    const tie = person.associations.find((a) => a.associationId === id)!;
    return sentence(`${merged}, ${associationPhrase(tie.role, tie.side).toLowerCase()} ${kept}`, tie.untrusted.notes);
  });
  const possibleMatches = removed.possibleMatchIds.map((id) => {
    const tie = person.possibleMatches.find((m) => m.id === id)!;
    return sentence(`the note that ${merged} and ${kept} may be the same person`, tie.untrusted.notes);
  });
  return [...relationships, ...facts, ...associations, ...possibleMatches];
}

/** Each citation that names both people, as a link to it reads: its source's title and where in the source it is. */
export function citationsNamingBoth(preview: PersonMergePreview): { citationId: string; text: string }[] {
  return preview.citationIdsNamingBoth.map((citationId) => {
    const named = preview.person.namedIn.find((n) => n.citationId === citationId);
    const text = joinKnown([named?.untrusted.sourceTitle ?? null, longLocator(named?.locator)], ', ');
    return { citationId, text: text || 'a citation' };
  });
}

/** How many records of each kind a merge moves and how many repeats it combines, leaving out what is none. */
export function mergeSummary({ moved, combined }: PersonMergePreview): string {
  const counted = (counts: [count: number, one: string, several?: string][]) =>
    joinedList(counts.filter(([count]) => count > 0).map(([count, one, several]) => countText(count, one, several)));
  const moves = counted([
    [moved.facts, 'fact'],
    [moved.relationships, 'relationship'],
    [moved.associations, 'association'],
    [moved.possibleMatches, 'possible match', 'possible matches'],
    [moved.names, 'name'],
    [moved.externalIds, 'external ID'],
    [moved.citations, 'citation'],
    [moved.memos, 'memo'],
  ]);
  const combines = counted([
    [combined.facts, 'repeated fact'],
    [combined.relationships, 'repeated relationship'],
    [combined.associations, 'repeated association'],
    [combined.possibleMatches, 'repeated possible match', 'repeated possible matches'],
  ]);
  const sentences = [moves && `Moves ${moves}.`, combines && `Combines ${combines}.`].filter((s) => s !== '');
  return sentences.join(' ') || 'Nothing moves.';
}
