import { AssociationView, PersonView, PossibleMatchView, RelationshipView } from '../core/models';

/** A woman of one name with nothing else recorded about her, unless more is given. */
export function personView(id: string, name: string, overrides: Partial<PersonView> = {}): PersonView {
  return {
    id,
    sex: 'female',
    untrusted: { notes: null },
    lifeStatus: null,
    version: 1,
    photo: null,
    names: [{ id: `n-${id}`, order: 0, untrusted: { nameAsWritten: name }, type: null, sortKey: name.toLowerCase(), parts: [] }],
    facts: [],
    relationships: [],
    externalIds: [],
    namedIn: [],
    couples: [],
    associations: [],
    possibleMatches: [],
    masked: false,
    ...overrides,
  };
}

/** A relationship by birth that the person shown has to `otherPerson` as their child, with no notes or citations, unless more is given. */
export function relationshipView(id: string, otherPerson: RelationshipView['otherPerson'], overrides: Partial<RelationshipView> = {}): RelationshipView {
  return {
    id,
    relationshipType: 'birth',
    status: null,
    role: 'child',
    otherPerson,
    coParents: [],
    untrusted: { notes: null },
    order: 0,
    unsourced: true,
    citations: [],
    ...overrides,
  };
}

/** An association in which the person shown held `role` towards `otherPerson`, with no notes or citations, unless more is given. */
export function associationView(id: string, role: string, otherPerson: AssociationView['otherPerson'], overrides: Partial<AssociationView> = {}): AssociationView {
  return {
    kind: 'association',
    role,
    side: 'held',
    citationId: null,
    citationNameId: null,
    associationId: id,
    eventType: null,
    about: [],
    names: [],
    otherPerson,
    citations: [],
    date: null,
    untrusted: { sourceTitle: null, notes: null },
    ...overrides,
  };
}

/** An open possible match with `otherPerson` that the Tree follows, with no notes, unless more is given. */
export function possibleMatchView(id: string, otherPerson: PossibleMatchView['otherPerson'], overrides: Partial<PossibleMatchView> = {}): PossibleMatchView {
  return { id, otherPerson, status: null, followed: true, untrusted: { notes: null }, ...overrides };
}
