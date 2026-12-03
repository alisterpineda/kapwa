import { label } from '../core/labels';
import { FactView } from '../core/models';

/** Words for a fact the person already has, so the user can tell which one to cite. */
export function describe(fact: FactView): string {
  const when = fact.untrusted.dateAsWritten ?? fact.date?.normalized ?? null;
  const where = fact.untrusted.placeAsWritten ?? fact.place?.untrusted.name ?? null;
  const words = [fact.untrusted.value, when, where].filter((part): part is string => !!part);
  return words.length > 0 ? words.join(', ') : label(fact.type);
}
