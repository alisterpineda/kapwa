/** The camelCased views the API returns. Record text sits under `untrusted` and is only ever interpolated. */

import type { Role } from './session.service';

export interface LifeStatusView {
  status: 'living' | 'deceased' | 'unknown';
  /**
   * What the status rests on: a death, burial, birth or baptism of their own; what a birth more than 110 years ago was
   * inferred from; or, when unknown, that nothing dates them or that what does is contradicted.
   */
  reason: 'death' | 'burial' | 'birth' | 'baptism' | 'own_fact' | 'child' | 'parent_death' | 'parent' | 'no_dates' | 'conflict';
  /**
   * The year written in the date of an own fact, or the last year that the relative's birth or death can have been; null for
   * a death, a burial and an unknown status.
   */
  year: number | null;
}

export interface PersonView {
  id: string;
  sex: string;
  /** The person's own notes, about them as a whole; null when there are none or the read withholds them. */
  untrusted: { notes: string | null };
  /** Whether the person is living, derived from their own facts; null when the read withholds it. */
  lifeStatus: LifeStatusView | null;
  version: number;
  names: NameView[];
  facts: FactView[];
  relationships: RelationshipView[];
  externalIds: ExternalIdView[];
  namedIn: NamedInCitationView[];
  /** The framed photo the person owns, or null when there is none. */
  photo: PersonPhotoView | null;
  /** Each other child of a parent the person has a tie to, ordered by birth date with the undated last. */
  siblings?: SiblingView[];
  /** Children's births and parents', spouses' and partners' deaths that have a date, in date order. */
  familyEvents?: FamilyEventView[];
  /** The couples the person forms, worked out from their own facts, ordered by their first dated fact with the undated last. */
  couples: CoupleView[];
  /** Ties drawn from the roles on citation names, in both directions, in date order with the undated last. */
  associations: AssociationView[];
  /** Whom the person may be the same as, the open ones first. */
  possibleMatches: PossibleMatchView[];
  /** Whether the reader is given only the person's name, sex and family ties, as of someone shown as living. */
  masked: boolean;
}

/**
 * One tie to other people. Kind `citation_role` comes from the role on a citation name: side `held` is a line for the person a
 * role name is linked to (`citationNameId` is that name, `about` the people the citation's event is about), and side `about` is
 * one line per role for each person the event is about (`names` are the citation's names with that role). `eventType` is the
 * citation's record event, null when it has none or the read withholds it; a citation with no event gives the source title.
 * Kind `association` is an association record: side `held` when the person is its from person, `about` when its to person, with
 * `associationId`, `otherPerson` the person at the other end, `citations` the citations it cites and `untrusted.notes` its notes.
 */
export interface AssociationView {
  kind: 'citation_role' | 'association';
  role: string;
  side: 'held' | 'about';
  citationId: string | null;
  citationNameId: string | null;
  associationId: string | null;
  eventType: string | null;
  about: RelatedPersonView[];
  names: AssociationNameView[];
  otherPerson: RelatedPersonView | null;
  citations: CitationLinkView[];
  date: DateView | null;
  untrusted: UntrustedAssociationText;
}

/** A citation name in an `about` line: the person it is linked to, if any, and the name as written. */
export interface AssociationNameView {
  citationNameId: string;
  person: RelatedPersonView | null;
  untrusted: UntrustedName;
}

export interface UntrustedAssociationText {
  sourceTitle: string | null;
  notes: string | null;
}

/**
 * Someone the person may be the same as. `status` is null while the match is open, and the Tree follows one that is `followed`:
 * an open one whose two people have no other open one.
 */
export interface PossibleMatchView {
  id: string;
  otherPerson: RelatedPersonView;
  status: string | null;
  followed: boolean;
  untrusted: { notes: string | null };
}

/** A couple the person forms with another person: spouse or partner, how it began and ended, and the facts behind it. */
export interface CoupleView {
  person: RelatedPersonView;
  relation: 'spouse' | 'partner';
  /** One per fact, in date order with the undated last. */
  marks: CoupleMarkView[];
  factIds: string[];
}

/** One fact of a couple: its type and date, and its kind, the fact's value. */
export interface CoupleMarkView {
  factId: string;
  type: string;
  date: DateView | null;
  untrusted: UntrustedMarkText;
}

export interface UntrustedMarkText {
  kind: string | null;
}

/**
 * What merging a person into another would do: both people as they are, the version of them the answer was worked out from, what
 * they differ in, the ties between them that would be removed, and what would move or be combined.
 */
export interface PersonMergePreview {
  person: PersonView;
  into: PersonView;
  fingerprint: string;
  differences: PersonMergeDifferences;
  removed: PersonMergeTies;
  citationIdsNamingBoth: string[];
  moved: PersonMergeMoves;
  combined: PersonMergeCombined;
}

/** `facts` holds each fact type whose preferred fact differs, in the order birth, baptism, confirmation, death, burial. */
export interface PersonMergeDifferences {
  sex: boolean;
  photo: boolean;
  name: boolean;
  notes: boolean;
  facts: PersonMergeFactChoice[];
}

export interface PersonMergeFactChoice {
  type: string;
  personFactId: string;
  intoFactId: string;
}

export interface PersonMergeTies {
  relationshipIds: string[];
  factIds: string[];
  associationIds: string[];
  possibleMatchIds: string[];
}

/** `citations` and `memos` count each citation that names the person and each memo that links to them once. */
export interface PersonMergeMoves {
  facts: number;
  relationships: number;
  associations: number;
  possibleMatches: number;
  names: number;
  externalIds: number;
  citations: number;
  memos: number;
}

export interface PersonMergeCombined {
  facts: number;
  relationships: number;
  associations: number;
  possibleMatches: number;
}

/** Whose value a merge keeps: the merged person's (`person`) or that of the person kept (`into`). */
export type PersonMergeChoice = 'person' | 'into';

/** A choice left out is `into`, and `both` for notes. `personFactTypes` are the fact types whose preferred fact is the merged person's. */
export interface PersonMergeChoices {
  sex?: PersonMergeChoice;
  photo?: PersonMergeChoice;
  name?: PersonMergeChoice;
  notes?: PersonMergeChoice | 'both';
  personFactTypes?: string[];
}

/** What a merge of a person into another is sent with: the fingerprint of the preview it was made from, and the choices. */
export interface PersonMerge {
  intoPersonId: string;
  fingerprint: string;
  choices?: PersonMergeChoices;
}

/** A square frame as fractions of the image: left and width of its width, top and height of its height. */
export interface PhotoFrameView {
  left: number;
  top: number;
  width: number;
  height: number;
}

/** The person's photo; `fromMediaId` or `fromCitationImageId` names what it was taken from, and `originalRemoved` says that file or image is gone. */
export interface PersonPhotoView {
  key: string;
  fromMediaId: string | null;
  fromCitationImageId: string | null;
  originalRemoved: boolean;
  frame: PhotoFrameView;
}

/** What a photo can be taken from: a file on a source or an image of a citation. */
export type PhotoChoiceKind = 'file' | 'citation_image';

/** One set of bytes a photo can be taken from: a file on a source (`file`) or an image of a citation (`citation_image`). */
export interface PhotoChoice {
  kind: PhotoChoiceKind;
  id: string;
  sourceId: string;
  citationId: string | null;
  contentType: string;
  byteSize: number;
  sha256: string;
  untrusted: { name: string | null; sourceTitle: string; locator: string | null };
}

export interface PhotoChoicesResult {
  choices: PhotoChoice[];
  truncated: boolean;
}

export interface SiblingView {
  person: RelatedPersonView;
  /** Each parent the sibling shares with the person, with the sibling's tie to that parent. */
  through: SiblingTieView[];
}

export interface SiblingTieView {
  parent: RelatedPersonView;
  relationshipType: string;
  status: string | null;
}

export interface FamilyEventView {
  factId: string;
  type: string;
  relation: 'child' | 'parent' | 'spouse' | 'partner';
  person: RelatedPersonView;
  date: DateView;
}

export interface ExternalIdView {
  id: string;
  system: string;
  untrusted: { value: string };
}

/** An external ID as a write sends it: its system and the ID alone. */
export interface NewExternalId {
  system: string;
  value: string;
}

export interface NameView {
  id: string;
  order: number;
  /** One of `nameTypes`, or null when no one has said. */
  type: string | null;
  untrusted: UntrustedName;
  sortKey: string;
  parts: NamePartView[];
}

export interface NamePartView {
  type: string;
  untrusted: { value: string };
}

export interface RelatedPersonView {
  personId: string;
  sex: string | null;
  untrusted: UntrustedName;
  life?: LifeDatesView | null;
}

/**
 * How two people are related: each way by the connections, the closest first, and `more`, how many further ones are
 * left out. Those that hold only if the people of a possible match are the same come after all the others. `people` holds
 * everyone the connections name, the two themselves and both people of each possible match.
 */
export interface KinshipView {
  personId: string;
  otherPersonId: string;
  people: TreePersonView[];
  connections: KinshipConnectionView[];
  /**
   * Every couple recorded among the people on a way, whether or not one runs through them, each once, and the couple of a way
   * that takes it from the other person of a possible match, under the person shown.
   */
  couples: KinshipPartnersView[];
  /** The possible matches the connections rest on, each once, and an open one between the two themselves, followed or not. */
  possibleMatches: KinshipPossibleMatchView[];
  more: number;
}

/** Two people who may be the same. `personId` is the one shown on the first connection that rests on it, or the first of the two compared. */
export interface KinshipPossibleMatchView {
  possibleMatchId: string;
  personId: string;
  otherPersonId: string;
}

export interface KinshipPartnersView {
  personId: string;
  partnerPersonId: string;
  relation: 'spouse' | 'partner';
  ended: boolean;
  unsourced: boolean;
}

/**
 * One way the two are related: `kin` is what the other person is to the person, such as "great-uncle's wife", and
 * `kinOf` says the same, by ID, of everyone else on the way. `shared` is what the ancestors the two share are to each of
 * them, such as "grandparents"; null in a direct line or through a couple. `possibleMatchIds` are the possible matches it
 * rests on, empty when it holds without one: it needs them all but those also in `alternativeMatchIds`, of which it needs at
 * least one, though one alone may not be enough.
 */
export interface KinshipConnectionView {
  kin: string;
  ancestorIds: string[];
  toPerson: KinshipStepView[];
  toOther: KinshipStepView[];
  couple: KinshipCoupleView | null;
  kinOf: Record<string, string>;
  shared: { toPerson: string; toOther: string } | null;
  possibleMatchIds: string[];
  alternativeMatchIds: string[];
}

/** One generation down: the person, and their links to the person or people one generation up. */
export interface KinshipStepView {
  personId: string;
  links: KinshipLinkView[];
}

/** `possibleMatchIds` are the possible matches whose other person the relationship names in place of the one shown. */
export interface KinshipLinkView {
  relationshipId: string;
  parentPersonId: string;
  relationshipType: string;
  status: string | null;
  unsourced: boolean;
  possibleMatchIds: string[];
}

/**
 * The couple at one end. `side` says which of the two is in it, and `partnerPersonId` is who the steps lead to there.
 * `children` are those two co-parents share, the eldest first; empty for spouses and partners. `possibleMatchIds` are the
 * possible matches whose other person the couple is recorded for; empty for co-parents, whose children's links say it.
 */
export interface KinshipCoupleView {
  side: 'person' | 'other';
  partnerPersonId: string;
  relation: 'spouse' | 'partner' | 'co_parent';
  ended: boolean;
  unsourced: boolean;
  children: KinshipStepView[];
  possibleMatchIds: string[];
}

/** The dates of a person's preferred birth and death facts; null when neither has a date. */
export interface LifeDatesView {
  birth: DateView | null;
  death: DateView | null;
}

export interface UntrustedName {
  nameAsWritten: string | null;
}

export interface DateView {
  normalized: string;
  sortDate: string;
  sortDateEnd?: string | null;
  qualifier: string;
  calendar: string;
}

export interface PlaceView {
  id: string;
  parentPlaceId?: string | null;
  untrusted: { name: string };
}

/** What a military service holds instead of a value, each only when recorded. */
export interface FactDetails {
  militaryForce?: string | null;
  unit?: string | null;
  rank?: string | null;
}

export interface FactView {
  id: string;
  type: string;
  kind: 'event' | 'state';
  untrusted: FactDetails & { value: string | null; notes: string | null };
  participants: FactParticipantView[];
  date?: DateView | null;
  place?: PlaceView | null;
  order: number;
  unsourced: boolean;
  citations: CitationLinkView[];
}

export interface CitationLinkView {
  citationLinkId: string;
  citationId: string;
  sourceId: string;
  recordDate?: DateView | null;
  locator?: CitationLocatorView | null;
  /** The persons the citation's names are linked to. */
  personIds?: string[];
  /** The first few names the citation writes, in its order. */
  untrusted: { sourceTitle: string | null; names?: string[] };
}

export interface NamedInCitationView {
  citationNameId: string;
  citationId: string;
  sourceId: string;
  recordDate?: DateView | null;
  locator?: CitationLocatorView | null;
  untrusted: { nameAsWritten: string | null; notes: string | null; sourceTitle: string | null };
  role?: string | null;
}

/** Where the citation is in its source. */
export interface CitationLocatorView {
  untrusted: {
    locator: string | null;
  };
  repositories: CitationHoldingView[];
}

export interface CitationHoldingView {
  id: string;
  holdingId: string;
  repositoryId: string;
  untrusted: {
    repositoryName: string;
    locator: string | null;
    url: string | null;
    holdingUrl: string | null;
  };
}

export interface FactParticipantView {
  personId: string;
  role: string;
  sex: string | null;
  untrusted: { roleAsWritten: string | null; nameAsWritten: string | null };
  life?: LifeDatesView | null;
}

export interface RelationshipView {
  id: string;
  relationshipType: string;
  status: string | null;
  role: string;
  otherPerson: RelatedPersonView;
  coParents: RelatedPersonView[];
  untrusted: { notes: string | null };
  order: number;
  unsourced: boolean;
  citations: CitationLinkView[];
}

export interface CitationView {
  id: string;
  version: number;
  source: SourceSummaryView;
  date?: DateView | null;
  recordDate?: DateView | null;
  isPrivate: boolean;
  untrusted: {
    locator: string | null;
    notes: string | null;
    /** The record's own words, as written. */
    transcription: string | null;
  };
  /** The citation's translations, in order of language tag. */
  translations: CitationTranslationView[];
  repositories: CitationHoldingView[];
  media: MediaView[];
  names: CitationNameView[];
  cites: CitedView[];
}

/** A translation of a citation's transcription into one language. */
export interface CitationTranslationView {
  id: string;
  /** The language's tag, such as `en`. */
  language: string;
  languageName: string;
  /** Whether the transcription changed after this translation was last saved. */
  transcriptionChanged: boolean;
  untrusted: { text: string };
}

/** A language a translation can be written in. */
export interface Language {
  tag: string;
  name: string;
}

export interface CitationNameView {
  id: string;
  position: number;
  untrusted: { nameAsWritten: string | null; notes: string | null };
  person: RelatedPersonView | null;
  /** Who the person was in the citation: a term of `citationNameRoles`, or none for a principal or a principal's parent. */
  role?: string | null;
}

export interface CitedView {
  citationLinkId: string;
  position: number;
  targetType: string;
  targetId: string;
  factOrRelationshipType: string | null;
  targetDeleted: boolean;
  persons: RelatedPersonView[];
  fact?: CitedFactView | null;
  relationship?: CitedRelationshipView | null;
  citedByCount?: number;
  association?: CitedAssociationView | null;
}

export interface CitedAssociationView {
  role: string;
  untrusted: { notes: string | null };
}

export interface CitedFactView {
  untrusted: FactDetails & { value: string | null };
  participants: { personId: string; role: string; untrusted: { roleAsWritten: string | null; nameAsWritten: string | null } }[];
  date: DateView | null;
  place: PlaceView | null;
}

export interface CitedRelationshipView {
  relationshipType: string;
  status: string | null;
  untrusted: { notes: string | null };
}

export interface MediaView {
  mediaId: string;
  citationId: string | null;
  citationHoldingId: string | null;
  /** The source a file belongs to; null for a citation image. */
  sourceId: string | null;
  /** The holdings of its source a file came from; empty for a citation image. */
  holdingIds: string[];
  contentType: string;
  byteSize: number;
  sha256: string;
  /** A file's name, which it was uploaded under until renamed, the name it was uploaded under, and its notes; a citation image has no notes. */
  untrusted: { name: string | null; originalFileName: string | null; notes: string | null };
}

/** A source's hold at one repository: the repository it is kept at, and a note on it. */
export interface HoldingView {
  id: string;
  repositoryId: string;
  untrusted: { repositoryName: string; note: string | null; url: string | null };
}

export interface SourceSummaryView {
  id: string;
  holdings: HoldingView[];
  date?: DateView | null;
  isPrivate: boolean;
  untrusted: { title: string; notes: string | null };
}

export interface SearchResult {
  kind: string;
  results: SearchHit[];
  truncated: boolean;
}

export interface SearchHit {
  id: string;
  sex: string | null;
  lifeStatus: LifeStatusView | null;
  parentPlaceId: string | null;
  /**
   * A person hit comes with these: their preferred birth's and death's dates, their parents, and the baptism's date
   * when the birth has none and the burial's when the death has none.
   */
  life?: LifeDatesView | null;
  baptism?: DateView | null;
  burial?: DateView | null;
  parents?: RelatedPersonView[];
  /** A file hit comes with these four: its type and size in bytes, the source that holds it, and the repositories of the holdings it came from, empty when it lists none. */
  contentType?: string;
  byteSize?: number;
  sourceId?: string;
  repositoryIds?: string[];
  /** `parentNames` comes with a place only: the places it sits in, its parent first and the root last. */
  untrusted: { nameAsWritten: string | null; writtenAs: string | null; writtenInSourceTitle: string | null; parentNames?: string[] | null; newNames?: string[] | null; originalFileName?: string | null; sourceTitle?: string; repositoryNames?: string[] };
}

/** One page of the people list, how many people match in all, and the counts the filters show beside their options. */
export interface PersonListResult {
  results: PersonListItem[];
  total: number;
  page: number;
  pageSize: number;
  facets: PersonListFacets;
}

/**
 * A person as the list shows them. A null value is withheld from the reader: `lifeStatus` for anyone but viewers, editors
 * and admins, and the dates, counts and photo for a living person the reader may not see in full. `photoKey` names the
 * person's photo for `photoUrl`; null when they have none.
 */
export interface PersonListItem {
  id: string;
  sex: string;
  photoKey: string | null;
  lifeStatus: LifeStatusView | null;
  born: LifeYearView | null;
  died: LifeYearView | null;
  citations: number | null;
  unsourcedFacts: number | null;
  parents: number | null;
  addedAt: string;
  untrusted: { nameAsWritten: string | null; writtenAs: string | null; writtenInSourceTitle: string | null };
}

/** The year of a person's preferred birth or death, and the fact it comes from: birth or baptism, death or burial. */
export interface LifeYearView {
  year: number;
  fact: 'birth' | 'baptism' | 'death' | 'burial';
}

/** For each filter, how many people match with that option picked and every other filter as it is. */
export interface PersonListFacets {
  sex: Record<string, number>;
  /** Null for anyone but viewers, editors and admins. */
  status: Record<string, number> | null;
}

/** The surnames a surname filter can pick from, most common first, with how many people each would keep. */
export interface SurnameOptionsResult {
  surnames: { count: number; untrusted: { surname: string } }[];
}

/** What one text finds in every kind: each group as that kind's own search or list answers it. */
export interface SearchAllResult {
  persons: SearchResult;
  citations: CitationListResult;
  memos: SearchResult;
  places: SearchResult;
  sources: SearchResult;
  repositories: SearchResult;
  files: SearchResult;
}

/** The ways a typed place path, most specific name first and separated by commas, reads against the tree. */
export interface PlacePathMatches {
  matches: PlacePathMatch[];
}

/**
 * One reading of a typed path: the deepest place along it that exists, or none, with its name and those above it,
 * and the names still to create below it, top first. With none to create, the path names that place.
 */
export interface PlacePathMatch {
  placeId: string | null;
  untrusted: { placeNames: string[]; newNames: string[]; writtenAs?: string | null };
}

/** The citations of the tree, newest first, or those a search found. */
export interface CitationListResult {
  results: CitationListItem[];
  truncated: boolean;
}

export interface CitationListItem {
  citationId: string;
  sourceId: string;
  createdAt: string;
  /** The record date: the citation's own, else its source's. */
  date: DateView | null;
  /** The persons the citation's names are linked to. */
  personIds: string[];
  /** Whether the citation or its source is private; absent on a row drawn from a fact's citation links, which do not say. */
  isPrivate?: boolean;
  untrusted: {
    sourceTitle: string;
    locator: string | null;
    /** The first few names the citation writes, in its order. */
    names: string[];
  };
}

/** One source: its text and every citation under it, in register order. */
export interface SourcePageView {
  id: string;
  version: number;
  isPrivate: boolean;
  untrusted: { title: string; notes: string | null };
  date?: DateView | null;
  holdings: HoldingView[];
  files: MediaView[];
  citations: CitationListItem[];
}

export interface PedigreeSlotView {
  number: number;
  personId: string;
  sex: string;
  moreParents: number;
  untrusted: UntrustedName;
  life?: LifeDatesView | null;
  birthPlace?: { name: string } | null;
  /** Set on a slot of the last generation read when the person has a parent the chart would draw. */
  parentsBeyond?: boolean;
  /** Set by the tree on a slot whose person is also drawn between it and the root; nothing is drawn or offered beyond it. */
  repeated?: boolean;
  /** The person's photo, read with `photoUrl`; null when they have none or it is withheld. */
  photoKey?: string | null;
  /**
   * How many other people the tree draws the same parents for by recorded relationships, never through a possible match,
   * which the siblings read lists.
   */
  siblings?: number;
  /** Set on a parent the person below them has only if they are someone else, and says who. */
  throughMatch?: PossibleMatchPersonView | null;
}

/** The person of a followed possible match whose parents or families the tree draws for the other. */
export interface PossibleMatchPersonView {
  possibleMatchId: string;
  personId: string;
  untrusted: UntrustedName;
}

/** A person with their siblings in the tree: `children` holds them all, the person included, in birth order. */
export interface TreeSiblingsView {
  personId: string;
  children: TreePersonView[];
}

export interface PedigreeView {
  rootPersonId: string;
  slots: PedigreeSlotView[];
}

/** A person as a box in the tree shows them. */
export interface TreePersonView {
  personId: string;
  sex: string;
  untrusted: UntrustedName;
  life?: LifeDatesView | null;
  birthPlace?: { name: string } | null;
  /** The person's photo, read with `photoUrl`; null when they have none or it is withheld. */
  photoKey?: string | null;
}

/**
 * One of a person's families on the descendants side: a couple (the other person in `coParents`, and in `couple` how
 * it began and ended), other parents the person forms no couple with, or the children whose other parent is not
 * recorded (`coParents` empty). `throughMatch` is set on a family that is the person's only if they are someone else, and
 * says whose it is. `closed` is the tree's own mark on a family whose children it hides.
 */
export type DescentFamilyView = {
  coParents: TreePersonView[];
  children: DescendantView[];
  throughMatch?: PossibleMatchPersonView | null;
  closed?: boolean;
} & (
  | { kind: 'couple'; couple: DescentCoupleView }
  | { kind: 'coParents' | 'unrecorded'; couple?: null }
);

/** A couple family's tie: spouse or partner, and its marks in date order. */
export interface DescentCoupleView {
  relation: 'spouse' | 'partner';
  marks: CoupleMarkView[];
}

/** A person on the descendants side; `childrenBeyond` is set on the last generation read when there are children. */
export interface DescendantView {
  person: TreePersonView;
  families: DescentFamilyView[];
  childrenBeyond: boolean;
}

export interface DescendantsView {
  rootPersonId: string;
  root: DescendantView;
}

/** The requests the app writes with. A text box or select the user left blank is left out, never sent empty. */
export interface NewPerson {
  nameAsWritten: string;
  sex?: string;
  nameParts?: { type: string; value: string }[];
  notes?: string;
}

export interface NewPersonName {
  nameAsWritten: string;
  nameParts?: { type: string; value: string }[];
  type?: string | null;
}

/** A parent, spouse or child to add: an existing person or a new one, never both. */
export interface NewRelative {
  relation: 'parent' | 'spouse' | 'child';
  personId?: string;
  person?: NewPerson;
  relationshipType?: string;
  status?: string;
  citations?: { citationId: string }[];
  /** The reasoning behind the tie; for a spouse or partner, kept on the marriage or partnership fact. */
  notes?: string;
  /** For a spouse or partner: the fact that records the couple; the server writes a marriage when it is left out. */
  factType?: 'marriage' | 'partnership';
}

/** An association from the person in the address, who held the role, to another person, with the citations it is to cite. */
export interface NewAssociation {
  toPersonId: string;
  role: string;
  notes?: string;
  citations?: { citationId: string }[];
}

/** An association's role and notes, saved whole, with the changes to its citation links. */
export type AssociationEdit = { role: string; notes: string | null } & CitationChanges;

/** A possible match's status, null while it is open, and notes, saved whole. */
export interface PossibleMatchEdit {
  status: string | null;
  notes: string | null;
}

/** A fact about a person, saved from their page: the person is its only participant, and it may cite several citations. */
export interface NewPersonFact extends FactDetails {
  type: string;
  value: string | null;
  date: string | null;
  placeId: string | null;
  notes: string | null;
  citations?: { citationId: string }[];
  /** For a fact about a couple: the couple's other person, who takes the type's role beside the person. */
  otherPersonId?: string;
}

/** A repository a source is held at, given by name: the live repository of that name is used, or one is made. */
export interface NewHolding {
  repositoryName: string;
  note?: string | null;
  url?: string | null;
}

/** A source made along with its first citation. A field left blank is left out. */
export interface NewSource {
  title: string;
  notes?: string;
  holdings?: NewHolding[];
}

/** A row of a citation's Repositories list as saved: a stored copy by its `id`, or a new one by a repository ID or name. */
export interface CitationRepositoryRow {
  /** The ID of the stored copy the row stands for; left out for a new one. */
  id?: string;
  /** The repository, when it is one in the tree. A stored copy names its own. */
  repositoryId?: string;
  /** The name of a repository to find or make, when `repositoryId` is not given. */
  repositoryName?: string;
  locator?: string;
  url?: string;
}

/** The fields of a citation the form writes. A field left blank is left out. */
export interface NewCitationFields {
  locator?: string;
  date?: string;
  notes?: string;
  /** Hides the citation from the public and guests. Left out, a new citation is not private and a stored one stays as it is. */
  isPrivate?: boolean;
  /** The record's own words, exactly as typed. Left out, a stored citation's transcription is emptied. */
  transcription?: string;
  /** The translations to add or update; each one named is recorded as matching the transcription. A stored translation not named stays as it is. */
  translations?: { language: string; text: string }[];
  /** The citation's copies to add or update. Left out, a stored citation's copies stay as they are; stored copies are removed only when listed under `remove.citationHoldingIds`. */
  repositories?: CitationRepositoryRow[];
}

/** A citation name's spelling and notes. */
export interface CitationNameDetails {
  nameAsWritten: string;
  notes: string | null;
  role?: string | null;
}

/** A source as the browser saves it: its title, notes and date, and whether it is private when that changed. Its holdings are saved one at a time and left as they are. */
export interface SourceSave {
  title: string;
  notes: string | null;
  date?: string | null;
  /** Left out, a new source is not private and a stored one stays as it is. */
  isPrivate?: boolean;
}

/** A person a citation name is linked to: one already in the tree, or a new one. */
export type PersonChoiceRequest = { personId: string } | { person: NewPerson };

/** A citation as the browser saves it whole: its source and locators, its names, and the facts and relationships it states. */
export interface CitationSaveRequest {
  sourceId?: string;
  source?: NewSource;
  citation: NewCitationFields;
  names?: CitationSaveName[];
  facts?: CitationSaveFact[];
  relationships?: CitationSaveRelationship[];
  remove?: CitationSaveRemovals;
}

/** What becomes of the facts and relationships a citation alone supports when its citation links to them go: kept uncited, or removed too. */
export type UnsupportedChoice = 'keep' | 'remove';

export interface CitationSaveName {
  ref: string;
  id?: string;
  nameAsWritten?: string | null;
  notes?: string;
  role?: string;
  personId?: string;
  person?: NewPerson;
}

export interface CitationSaveParticipant {
  name: string;
  role: string;
}

export interface CitationSaveFact {
  citationLinkId?: string;
  type?: string;
  participants?: CitationSaveParticipant[];
  factId?: string;
  value?: string;
  militaryForce?: string;
  unit?: string;
  rank?: string;
  date?: string;
  placeId?: string;
}

export interface CitationSaveRelationship {
  /** The ID of a relationship in the tree to cite, given alone: a line has this or the two people. */
  relationshipId?: string;
  from?: string;
  to?: string;
  relationshipType?: string;
}

export interface CitationSaveRemovals {
  nameIds?: string[];
  citationLinkIds?: string[];
  citationLinkIdsWithFactOrRelationship?: string[];
  citationHoldingIds?: string[];
  /** The tags of the languages whose translations are removed. */
  translationLanguages?: string[];
}

export interface SavedCitation {
  citationId: string;
  sourceId: string;
}

/** What a fact is edited to. A field left null is cleared. */
export interface FactEdit extends FactDetails {
  value: string | null;
  date: string | null;
  placeId: string | null;
  notes: string | null;
  /** Citations the fact is to be cited by too; one it already cites is not linked again. */
  addCitations?: { citationId: string }[];
  /** The IDs of the fact's citation links to remove; its other links stay as they are. */
  removeCitationLinkIds?: string[];
}

/** What changes to a fact's or relationship's citation links: those added, and the IDs of those removed. */
export type CitationChanges = Required<Pick<FactEdit, 'addCitations' | 'removeCitationLinkIds'>>;

/** Where a place is, in decimal degrees (WGS 84): both, or both null for a place with no coordinates and for a reader they are withheld from. */
export interface Coordinates {
  latitude: number | null;
  longitude: number | null;
}

/** A place directly under another, with how many facts are at it or at any place inside it and how many people (in a role other than parent) those facts name. */
export interface PlaceChildView extends PlaceView, Coordinates {
  factCount?: number;
  personCount?: number;
}

/**
 * A place's own page: the place, the places above it from its parent to the root, the places directly under it with their counts,
 * how many facts, people and citations the facts at exactly this place come to, and the same counted over this place and every
 * place inside it. The facts themselves are read apart.
 */
export interface PlacePageView extends Coordinates {
  id: string;
  version: number;
  untrusted: { name: string; alternativeNames: string[]; notes: string | null };
  ancestors: PlaceView[];
  children: PlaceChildView[];
  factCount: number;
  personCount?: number;
  citationCount?: number;
  withPlacesWithin: { factCount: number; personCount: number; citationCount: number };
}

/** One page of the facts listed on a place's page. */
export interface PlaceFactsResult {
  results: FactView[];
  /** How many facts the type filter keeps. */
  total: number;
  page: number;
  pageSize: number;
  /** Every type and how many facts have it, whatever the filter, in the order of each type's earliest date. */
  types: PlaceFactTypeCount[];
  /** The places below the one asked about that facts on this page are at. */
  places: PlaceWithinView[];
}

export interface PlaceFactTypeCount {
  type: string;
  count: number;
}

/** A place below another, with its name and those above it, up to but not including that one. */
export interface PlaceWithinView {
  id: string;
  untrusted: { names: string[] };
}

/** The places to draw on the map of all places, by name. */
export interface PlaceMapResult {
  pins: PlaceMapPin[];
  /** How many places have facts the filters keep and neither coordinates nor a place above them that has any. */
  unmappedPlaceCount: number;
  /** The types of the facts at any place, whatever the filters. */
  availableFactTypes: string[];
}

/**
 * A place with coordinates and facts to show: those at the place itself, and those rolled up to it, which are at places inside
 * it that have no coordinates. `rolledUpPlaces` holds the few of those places with the most facts.
 */
export interface PlaceMapPin {
  placeId: string;
  latitude: number;
  longitude: number;
  /** How many places it is in. */
  depth: number;
  directFactCount: number;
  rolledUpFactCount: number;
  rolledUpPlaceCount: number;
  rolledUpPlaces: { id: string; factCount: number; untrusted: { name: string } }[];
  untrusted: { name: string; parentPath?: string | null };
}

/** Where the facts of one person took place. A masked person, whom the reader is not shown, has no stops. */
export interface PersonMapResult {
  id: string;
  masked: boolean;
  /** In the order the person's page lists the facts. */
  stops: PersonMapStop[];
  /** How many facts have a place but neither it nor a place above it has coordinates. */
  unmappedFactCount: number;
  untrusted: { nameAsWritten: string | null };
}

/**
 * One fact of the person at a place. Its coordinates are those of its mapped place: its own place or, which makes the stop
 * approximate, the nearest place above that has any.
 */
export interface PersonMapStop {
  factId: string;
  type: string;
  date?: DateView | null;
  /** The date of the earliest record cited for a state with no date of its own. */
  recordDate?: DateView | null;
  /** What the stop is put in order by, null for an undated one. */
  effectiveSortDate?: string | null;
  placeId: string;
  mappedPlaceId: string;
  /** How many places the mapped place is in. */
  mappedPlaceDepth: number;
  latitude: number;
  longitude: number;
  isApproximate: boolean;
  /** False for a fact the person is on only as a parent. */
  isOwnFact: boolean;
  /** Whether it is a later account of something that happens once, whose first account may have no stop. */
  isAlternative: boolean;
  /** `parentPath` names the places the fact's own place is in. */
  untrusted: { placeName: string; parentPath?: string | null; mappedPlaceName: string };
}

/** What a place is created with, or replaced by: its name and, when it sits under another place, that place. Null coordinates clear them. */
export interface PlaceDetails extends Coordinates {
  name: string;
  parentPlaceId: string | null;
  /** The other spellings records use for it, in order. */
  alternativeNames: string[];
  notes: string | null;
}

/** A source held at a repository, and the note on that holding. */
export interface RepositorySourceView {
  sourceId: string;
  holdingId: string;
  untrusted: { title: string; note: string | null; url: string | null };
}

export interface RepositoryPageView {
  id: string;
  version: number;
  untrusted: { name: string; notes: string | null; url: string | null };
  sources: RepositorySourceView[];
}

/** What a repository is created with, or replaced by: its name, its notes and its link. */
export interface RepositoryDetails {
  name: string;
  notes: string | null;
  url: string | null;
}

/** A memo with what it links to, one list per kind of record. */
export interface MemoView {
  id: string;
  version: number;
  state: string | null;
  date: string | null;
  addedAt: string;
  /** The number the next citation the memo links to takes. */
  nextCitationNumber: number;
  people: MemoPersonView[];
  facts: MemoFactView[];
  relationships: MemoRelationshipView[];
  /** Ordered by number. */
  citations: MemoCitationView[];
  sources: MemoSourceView[];
  repositories: MemoRepositoryView[];
  memos: LinkedMemoView[];
  isPrivate: boolean;
  untrusted: { title: string; text: string | null };
}

export interface MemoPersonView {
  linkId: string;
  person: RelatedPersonView;
}

export interface MemoFactView {
  linkId: string;
  factId: string;
  type: string;
  date: DateView | null;
  participants: RelatedPersonView[];
  untrusted: FactDetails & { value: string | null };
}

export interface MemoRelationshipView {
  linkId: string;
  relationshipId: string;
  relationshipType: string;
  status: string | null;
  parent: RelatedPersonView;
  child: RelatedPersonView;
}

/** `number` is what the memo's text cites the citation by, as in `[1]`. */
export interface MemoCitationView {
  linkId: string;
  number: number;
  citationId: string;
  sourceId: string;
  recordDate: DateView | null;
  untrusted: { sourceTitle: string; locator: string | null };
}

export interface MemoSourceView {
  linkId: string;
  sourceId: string;
  untrusted: { title: string };
}

export interface MemoRepositoryView {
  linkId: string;
  repositoryId: string;
  untrusted: { name: string };
}

/** The memo at the other end of a link between two memos, whichever of them holds it. */
export interface LinkedMemoView {
  linkId: string;
  memoId: string;
  state: string | null;
  date: string | null;
  untrusted: { title: string };
}

/** What a memo is created with, or replaced by. */
export interface MemoDetails {
  title: string;
  text: string | null;
  date: string | null;
  state: string | null;
  /** Left out, a new memo is not private and a stored one stays as it is. */
  isPrivate?: boolean;
}

/** One record a memo is to link to, by the ID of its kind. */
export type MemoTarget =
  | { personId: string }
  | { factId: string }
  | { relationshipId: string }
  | { citationId: string }
  | { sourceId: string }
  | { repositoryId: string }
  | { memoId: string };

/** One person a new fact is about, and the part they play in it. A box left blank is left out. */
export interface NewFactParticipant {
  personId: string;
  role: string;
  roleAsWritten?: string;
}

/** A fact written fresh. A box left blank is left out. */
export interface NewFact {
  type: string;
  participants: NewFactParticipant[];
  value?: string;
  date?: string;
  placeId?: string;
}

/** A fact the citation states: a new one, or the ID of one the tree already holds, never both. */
export interface NewCitedFact {
  fact?: NewFact;
  factId?: string;
}

/** A relationship the citation states. For a parent and child, `fromPersonId` is the parent. */
export interface NewCitedRelationship {
  fromPersonId: string;
  toPersonId: string;
  relationshipType?: string;
  status?: string;
}

/** Which of the kinds of record that an admin can keep from an audience the reader is given. */
export interface ReadsView {
  sourceFiles: boolean;
  memos: boolean;
}

/**
 * Whether public access is on, what it gives the public and which ways there are to sign in, a shared password and an
 * account, which anyone may ask.
 */
export interface AccessView extends ReadsView {
  publicAccess: boolean;
  /** Whether there is a shared password to sign in with. */
  sharedPasswords: boolean;
  /** Whether there is an identity provider to sign in with an account. */
  accountSignIn: boolean;
}

/** The roles a shared password can give. */
export type SharedPasswordRole = 'guest' | 'viewer';

/** What a shared password is saved with. */
export interface SharedPasswordSave {
  name: string;
  password: string;
  role: SharedPasswordRole;
}

/** One shared password in the admin's list, readable. */
export interface SharedPasswordView extends SharedPasswordSave {
  id: string;
}

/** Whether pages show maps, and the MapLibre styles to draw them with, which are null while maps are off. */
export interface MapsView {
  enabled: boolean;
  lightStyleUrl: string | null;
  /** The light style's URL when no dark one is set. */
  darkStyleUrl: string | null;
}

/** What anyone may ask of the site: its name and how maps are drawn. */
export interface SiteView {
  siteName: string;
  maps: MapsView;
}

/** What an admin sets of maps. The styles are kept while maps are off. */
export interface MapSettingsView {
  enabled: boolean;
  lightStyleUrl: string | null;
  /** Null while there is none, and the light style is drawn in the dark theme too. */
  darkStyleUrl: string | null;
}

/** The map settings as set, for an admin, with the defaults to go back to and the OpenFreeMap styles to offer. */
export interface AdminMapsView extends MapSettingsView {
  defaults: MapSettingsView;
  openFreeMapLightStyleUrl: string;
  openFreeMapDarkStyleUrl: string;
  /** The longest style URL the server takes. */
  styleUrlMax: number;
}

/** The family the reader's home page shows. */
export interface HomeFamilyView {
  /** The reader's `own`, that of the tree's `starting` person, or `none`. */
  kind: 'own' | 'starting' | 'none';
  /** The starting person's surname, or null when their name has none or theirs is not the family shown. */
  surname: string | null;
  /** Whether to ask the reader who they are. */
  asksWho: boolean;
  /** The reader's person with their parents and grandparents. */
  own: PedigreeView | null;
  /** The starting person with their spouses, children and grandchildren. */
  starting: DescendantsView | null;
}

/** Each kind of record that has a page of its own. */
export type PageRecordType = 'person' | 'place' | 'source' | 'citation' | 'repository' | 'memo';

/** A record with a page, by its kind and ID. */
export interface RecordRef {
  type: PageRecordType;
  id: string;
}

/**
 * A record as a list that leads to it names it: by a person's first name, a citation's source title with where in it the
 * citation sits as `locator`, or another record's title. `life` is a person's dates and `state` a memo's state.
 * `deleted` says that it is no longer there, which only the latest changes name.
 */
export interface NamedRecordView extends RecordRef {
  life: LifeDatesView | null;
  state: string | null;
  deleted: boolean;
  untrusted: { title: string | null; locator: string | null };
}

/** A record the reader opened, and when they last did. */
export interface OpenedRecordView extends NamedRecordView {
  openedAt: string;
}

/** A record asked for by ID. `from` is the IDs asked for that lead to it, its own and those of records merged into it. */
export interface AskedRecordView extends NamedRecordView {
  from: string[];
}

/** A kind of record that a change counts. */
export type CountedRecordType = PageRecordType | 'fact' | 'relationship' | 'association' | 'possible_match' | 'media';

/**
 * One save of the tree's records. `subject` is the record with a page it is about, null when there is none, and `into` the one
 * a merge kept. `counts` is how many records of each kind it added or removed. An app is not named, only that there was one.
 */
export interface ChangeView {
  batchId: string;
  at: string;
  yours: boolean;
  throughApp: boolean;
  action: 'merged' | 'added' | 'removed' | 'changed';
  subject: NamedRecordView | null;
  subjectAdded: boolean;
  subjectDeleted: boolean;
  into: NamedRecordView | null;
  counts: Partial<Record<CountedRecordType, number>>;
  untrusted: { userName: string };
}

/** The tree's events that fall on one day of an earlier year: how many there are, and the first of them, oldest first. */
export interface HomeDayView {
  total: number;
  events: HomeEventView[];
}

/** One event of the day. */
export interface HomeEventView {
  factId: string;
  type: string;
  date: DateView;
  /** Whom it belongs to: at least one person, and never the parents a birth or baptism names. */
  people: RelatedPersonView[];
  place: { name: string } | null;
}

/** What an admin sets for everyone's home page. */
export interface AdminHomeView {
  /** The person whose family the home page starts from, or null while there is none. */
  startingPerson: RelatedPersonView | null;
}

/** The system settings, for an admin. */
export interface AdminSystemView {
  /** The site name as set, or null while it is unset and the default shows. */
  siteName: string | null;
  /** What the site is called while no name is set. */
  defaultSiteName: string;
  /** The longest site name the server takes. */
  siteNameMax: number;
  maps: AdminMapsView;
}

/** How living people show to one audience, as an admin sets it. */
export interface AudienceSettingsView {
  level: 'visible' | 'masked';
  sourceFiles: boolean;
  /** Whether the audience reads memos at all; a private one stays hidden either way. */
  memos: boolean;
}

/** Default living-people settings, as defined by the server. */
export interface LivingPeopleDefaultsView {
  public: AudienceSettingsView;
  guests: AudienceSettingsView;
  infersDeaths: boolean;
}

/** What the Living people card saves: how living people show to each audience, and who counts as living. */
export interface LivingPeopleSettingsView {
  public: AudienceSettingsView;
  guests: AudienceSettingsView;
  /** How many years after a death a person still shows as living does, or null while unset. */
  recentDeathYears: number | null;
  /** Whether people whose death is only inferred show in full, not as the living do. */
  infersDeaths: boolean;
}

/** Public access and how living people show to the public and to guests, for an admin. */
export interface AdminAccessView {
  publicAccess: boolean;
  public: AudienceSettingsView;
  guests: AudienceSettingsView;
  /** How many years after a death a person still shows as living does, or null while unset. */
  recentDeathYears: number | null;
  /** Whether people whose death is only inferred show in full, not as the living do. */
  infersDeaths: boolean;
  /** How many people `infersDeaths` shows in full who otherwise show as the living do, whether it is on or off. */
  inferredDeaths: number;
  defaults?: LivingPeopleDefaultsView;
}

/**
 * One user in the admin's list, with the role the user has and who they are in the tree, whoever chose it, or null for
 * nobody. An admin is given everyone in full, living people included.
 */
export interface UserTableItem {
  id: string;
  userName: string;
  role: Role;
  createdAt: string;
  person: TreePersonView | null;
}

/**
 * A page of the admin's list of users, whether their roles come from the identity provider's groups instead of being
 * set here, and how many users each role would match under the search alone.
 */
export interface UserTableResult {
  results: UserTableItem[];
  total: number;
  page: number;
  pageSize: number;
  rolesFromGroups: boolean;
  facets: { role: Record<Role, number> };
}

/** One option a searchable pick-list filter offers, with how many rows would match it under every other filter. */
export interface ListOption {
  id: string;
  count: number;
  untrusted: { label: string };
}

export interface ListOptionsResult {
  options: ListOption[];
}

/** One row of the citations list page. */
export interface CitationTableItem {
  id: string;
  sourceId: string;
  date: DateView | null;
  unlinkedCount: number;
  imageCount: number;
  addedAt: string;
  isPrivate: boolean;
  untrusted: {
    sourceTitle: string;
    locator: string | null;
  };
}

/** One page of the citations list, with the total number of matching citations. */
export interface CitationTableResult {
  results: CitationTableItem[];
  total: number;
  page: number;
  pageSize: number;
}

export interface PlaceTableItem {
  id: string;
  parentPlaceId: string | null;
  factCount: number;
  personCount: number;
  childCount: number;
  hasCoordinates: boolean;
  addedAt: string;
  untrusted: {
    name: string;
    parentPath: string | null;
    writtenAs: string | null;
  };
}

export interface PlaceTableResult {
  results: PlaceTableItem[];
  total: number;
  page: number;
  pageSize: number;
}

export interface SourceTableItem {
  id: string;
  date: DateView | null;
  repositoryCount: number;
  citationCount: number;
  fileCount: number | null;
  addedAt: string;
  isPrivate: boolean;
  untrusted: { title: string };
}

export interface SourceTableResult {
  results: SourceTableItem[];
  total: number;
  page: number;
  pageSize: number;
  showsFiles: boolean;
}

export interface RepositoryTableItem {
  id: string;
  sourceCount: number;
  addedAt: string;
  untrusted: { name: string; url: string | null };
}

export interface RepositoryTableResult {
  results: RepositoryTableItem[];
  total: number;
  page: number;
  pageSize: number;
}

/** `people`, `factIds` and `relationshipIds` are the people, facts and relationships the memo links to, in the order linked. */
export interface MemoTableItem {
  id: string;
  state: string | null;
  date: string | null;
  addedAt: string;
  people: RelatedPersonView[];
  factIds: string[];
  relationshipIds: string[];
  isPrivate: boolean;
  untrusted: { title: string };
}

export interface MemoTableResult {
  results: MemoTableItem[];
  total: number;
  page: number;
  pageSize: number;
}

export interface FileTableItem {
  id: string;
  sourceId: string;
  contentType: string;
  byteSize: number;
  uploadedAt: string;
  repositoryIds: string[];
  untrusted: {
    name: string | null;
    originalFileName: string | null;
    sourceTitle: string;
    repositoryNames: string[];
  };
}

export interface FileListFacets {
  type: Record<string, number>;
}

export interface FileTableResult {
  results: FileTableItem[];
  total: number;
  page: number;
  pageSize: number;
  facets: FileListFacets;
}

/** Whether an issue is wrong in the data or may expose a living person. */
export type IssueCategory = 'data' | 'privacy';

export type IssueKind =
  | 'fact_before_birth'
  | 'fact_after_death'
  | 'parent_not_older'
  | 'born_after_parent_death'
  | 'duplicate_relationship'
  | 'parent_child_loop'
  | 'duplicate_citation'
  | 'duplicate_couple_fact'
  | 'shared_external_id'
  | 'possible_duplicate_people'
  | 'citation_about_living'
  | 'memo_about_living'
  | 'photo_original'
  | 'living_name_in_text';

/**
 * A contradiction in the data or a possible leak about a living person. `detail` says which way the kind applies, such as
 * `names` or `backs`; `date` and `otherDate` are the two dates that contradict each other, as written. `untrusted.record`
 * is what the record is called, and `untrusted.people` the names of `personIds`, in the same order. `records` is every
 * record involved, `record` first, and `untrusted.records` what each is called, in the same order.
 */
export interface IssueView {
  key: string;
  /** Stands for the values behind the issue; a dismissal sends it back, so only what was read is dismissed. */
  fingerprint: string;
  kind: IssueKind;
  category: IssueCategory;
  detail: string | null;
  record: RecordRef;
  records: IssueRecordView[];
  personIds: string[];
  factType: string | null;
  date: string | null;
  otherDate: string | null;
  canMakePrivate: boolean;
  untrusted: { record: string | null; locator: string | null; people: string[]; records: UntrustedIssueRecord[] };
}

/** A record an issue involves, which unlike the issue's own `record` need not have a page. */
export interface IssueRecordView {
  type:
    | IssueView['record']['type']
    | 'fact'
    | 'relationship'
    | 'association'
    | 'possible_match'
    | 'holding'
    | 'media'
    | 'citation_name'
    | 'citation_image'
    | 'external_id';
  id: string;
}

/** A person's first name, a titled record's title and a citation's locator, or an external ID's value; nulls for a record with no name. */
export interface UntrustedIssueRecord {
  title: string | null;
  locator: string | null;
}

/** How many issues are open, and how many of those are privacy issues. */
export interface IssueCounts {
  open: number;
  openPrivacy: number;
}

export interface IssueListResult {
  results: IssueView[];
  total: number;
  page: number;
  pageSize: number;
  checkedAt: string | null;
  mayBeOutOfDate: boolean;
}

/** The signed-in user's own preferences, by area. */
export interface PreferencesView {
  self: SelfPreferenceView;
}

/** Who the user is: the person in the tree they have said they are, or null while they have not. */
export interface SelfPreferenceView {
  person: RelatedPersonView | null;
  /** Who the account's name suggests the user may be, or null when nobody is suggested. */
  suggestion?: SelfSuggestionView | null;
}

/** How many people in the tree the user may be, and the first of them. */
export interface SelfSuggestionView {
  total: number;
  people: SearchHit[];
}
