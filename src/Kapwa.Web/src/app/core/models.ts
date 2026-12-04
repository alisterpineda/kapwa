/** The camelCased views the API returns. Record text sits under `untrusted` and is only ever interpolated. */

export interface PersonView {
  id: string;
  sex: string;
  livingStatus: string;
  version: number;
  names: NameView[];
  facts: FactView[];
  relationships: RelationshipView[];
  externalIds: ExternalIdView[];
  namedIn: NamedInEntryView[];
}

export interface ExternalIdView {
  system: string;
  untrusted: { value: string };
}

export interface NameView {
  id: string;
  order: number;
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

export interface FactView {
  id: string;
  type: string;
  kind: 'event' | 'state';
  untrusted: { value: string | null; dateAsWritten: string | null; placeAsWritten: string | null };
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
  untrusted: { quote: string | null; note: string | null; sourceTitle: string | null };
}

export interface NamedInEntryView {
  citationNameId: string;
  citationId: string;
  sourceId: string;
  untrusted: { nameAsWritten: string | null; description: string | null; sourceTitle: string | null };
}

export interface FactParticipantView {
  personId: string;
  role: string;
  untrusted: { roleAsWritten: string | null; nameAsWritten: string | null };
}

export interface RelationshipView {
  id: string;
  kind: string;
  relationshipType: string;
  status: string | null;
  role: string;
  otherPerson: RelatedPersonView;
  order: number;
  unsourced: boolean;
  citations: CitationLinkView[];
}

export interface CitationView {
  id: string;
  version: number;
  source: SourceSummaryView;
  folioSide: string | null;
  accessDate: string | null;
  untrusted: {
    book: string | null;
    folio: string | null;
    entryNumber: string | null;
    film: string | null;
    imageNumber: string | null;
    url: string | null;
    notes: string | null;
  };
  media: MediaView[];
  externalIds: ExternalIdView[];
  names: EntryNameView[];
  cites: CitedConclusionView[];
}

export interface EntryNameView {
  id: string;
  position: number;
  untrusted: { nameAsWritten: string | null; description: string | null };
  person: RelatedPersonView | null;
}

export interface CitedConclusionView {
  citationLinkId: string;
  position: number;
  targetType: string;
  targetId: string;
  conclusionType: string | null;
  targetDeleted: boolean;
  persons: RelatedPersonView[];
  untrusted: { quote: string | null; note: string | null; sourceTitle: string | null };
  fact?: CitedFactView | null;
  relationship?: CitedRelationshipView | null;
  citedByCount?: number;
}

export interface CitedFactView {
  untrusted: { value: string | null; dateAsWritten: string | null; placeAsWritten: string | null };
  participants: { personId: string; role: string; untrusted: { roleAsWritten: string | null; nameAsWritten: string | null } }[];
  date: DateView | null;
  place: PlaceView | null;
}

export interface CitedRelationshipView {
  relationshipType: string;
  status: string | null;
}

export interface MediaView {
  mediaId: string;
  citationId: string;
  contentType: string;
  byteSize: number;
  sha256: string;
  untrusted: { caption: string | null };
}

export interface SourceSummaryView {
  id: string;
  derivedFromSourceId: string | null;
  untrusted: { title: string; repositoryName: string | null; notes: string | null };
}

export interface SearchResult {
  kind: string;
  results: SearchHit[];
  truncated: boolean;
}

export interface SearchHit {
  id: string;
  sex: string | null;
  livingStatus: string | null;
  parentPlaceId: string | null;
  untrusted: { nameAsWritten: string | null; writtenAs: string | null; writtenInSourceTitle: string | null };
}

/** The entries of the tree, newest first, or those a search found. */
export interface EntryListResult {
  results: EntryListItem[];
  truncated: boolean;
}

export interface EntryListItem {
  citationId: string;
  sourceId: string;
  folioSide: string | null;
  createdAt: string;
  untrusted: {
    sourceTitle: string;
    book: string | null;
    folio: string | null;
    entryNumber: string | null;
    film: string | null;
    imageNumber: string | null;
    /** The first few names the entry writes, in its order. */
    names: string[];
  };
}

/** One source: its text and every entry under it, in register order. */
export interface SourcePageView {
  id: string;
  version: number;
  derivedFromSourceId: string | null;
  untrusted: { title: string; repositoryName: string | null; notes: string | null };
  entries: EntryListItem[];
}

export interface PedigreeSlotView {
  number: number;
  personId: string;
  sex: string;
  moreParents: number;
  untrusted: UntrustedName;
}

export interface PedigreeView {
  rootPersonId: string;
  slots: PedigreeSlotView[];
}

/** The requests the app writes with. A text box or select the user left blank is left out, never sent empty. */
export interface NewPerson {
  nameAsWritten: string;
  sex?: string;
  livingStatus?: string;
  nameParts?: { type: string; value: string }[];
}

export interface NewPersonName {
  nameAsWritten: string;
  nameParts?: { type: string; value: string }[];
}

/** A parent, spouse or child to add: an existing person or a new one, never both. */
export interface NewRelative {
  relation: 'parent' | 'spouse' | 'child';
  personId?: string;
  person?: NewPerson;
  relationshipType?: string;
  status?: string;
}

/** A source made along with its first citation. A field left blank is left out. */
export interface NewSource {
  title: string;
  repositoryName?: string;
  notes?: string;
}

/** The locator fields of a citation. A field left blank is left out. */
export interface NewCitationFields {
  book?: string;
  folio?: string;
  folioSide?: string;
  entryNumber?: string;
  film?: string;
  imageNumber?: string;
  url?: string;
  accessDate?: string;
  notes?: string;
  externalId?: { system: string; value: string };
}

/** What an existing entry's locator fields are replaced with. A field left out is cleared. */
export type CitationEdit = Omit<NewCitationFields, 'externalId'>;

/** An entry name's spelling and description. */
export interface EntryNameDetails {
  nameAsWritten: string;
  description: string | null;
}

/** The parts of a source that are edited by hand. */
export interface SourceDetails {
  title: string;
  notes: string | null;
}

/** A person an entry name is linked to: one already in the tree, or a new one. */
export type PersonChoiceRequest = { personId: string } | { person: NewPerson };

/** A citation to create, under an existing source or a new one. */
export interface NewCitationRequest {
  sourceId?: string;
  source?: NewSource;
  citation: NewCitationFields;
}

/** An entry as the browser saves it whole: its source and locators, its names, and the facts and relationships it states. */
export interface EntrySaveRequest {
  sourceId?: string;
  source?: NewSource;
  citation: NewCitationFields;
  names?: EntrySaveName[];
  facts?: EntrySaveFact[];
  relationships?: EntrySaveRelationship[];
  remove?: EntrySaveRemovals;
}

/** What becomes of the facts and relationships an entry alone supports when its citations of them go: kept uncited, or removed too. */
export type UnsupportedChoice = 'keep' | 'remove';

export interface EntrySaveName {
  ref: string;
  id?: string;
  nameAsWritten?: string | null;
  description?: string;
  personId?: string;
  person?: NewPerson;
}

export interface EntrySaveParticipant {
  name: string;
  role: string;
}

export interface EntrySaveFact {
  citationLinkId?: string;
  type?: string;
  participants?: EntrySaveParticipant[];
  factId?: string;
  value?: string;
  dateAsWritten?: string;
  date?: string;
  placeAsWritten?: string;
  placeId?: string;
  quote?: string;
}

export interface EntrySaveRelationship {
  citationLinkId?: string;
  kind?: string;
  from?: string;
  to?: string;
  relationshipType?: string;
  quote?: string;
}

export interface EntrySaveRemovals {
  nameIds?: string[];
  citationLinkIds?: string[];
  citationLinkIdsWithConclusion?: string[];
}

export interface SavedEntry {
  citationId: string;
  sourceId: string;
}

/** What a fact is edited to. A field left null is cleared. */
export interface FactEdit {
  value: string | null;
  dateAsWritten: string | null;
  date: string | null;
  placeAsWritten: string | null;
  placeId: string | null;
}

/** A place's own page: the place, the places above it from its parent to the root, the places directly under it, and how many facts are there. */
export interface PlacePageView {
  id: string;
  version: number;
  untrusted: { name: string };
  ancestors: PlaceView[];
  children: PlaceView[];
  factCount: number;
}

/** What a place is created with, or replaced by: its name and, when it sits under another place, that place. */
export interface PlaceDetails {
  name: string;
  parentPlaceId: string | null;
}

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
  dateAsWritten?: string;
  date?: string;
  placeAsWritten?: string;
  placeId?: string;
}

/** A fact the entry cites: a new one, or the ID of one the tree already holds, never both. */
export interface NewCitedFact {
  fact?: NewFact;
  factId?: string;
  quote?: string;
  note?: string;
}

/** A relationship the entry cites. For a parent and child, `fromPersonId` is the parent. */
export interface NewCitedRelationship {
  kind: string;
  fromPersonId: string;
  toPersonId: string;
  relationshipType?: string;
  status?: string;
  quote?: string;
  note?: string;
}
