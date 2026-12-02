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
  entries: NamedInEntryView[];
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
  entryNameId: string;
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
  otherPerson: { personId: string; untrusted: UntrustedName };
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
  templateKey: string | null;
  templateVersion: number | null;
  untrusted: {
    book: string | null;
    folio: string | null;
    entryNumber: string | null;
    film: string | null;
    imageNumber: string | null;
    url: string | null;
    /** The template fields as a JSON string. */
    fields: string | null;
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
  person: { personId: string; untrusted: UntrustedName } | null;
}

export interface CitedConclusionView {
  citationLinkId: string;
  position: number;
  targetType: string;
  targetId: string;
  conclusionType: string | null;
  targetDeleted: boolean;
  persons: { personId: string; untrusted: UntrustedName }[];
  untrusted: { quote: string | null; note: string | null; sourceTitle: string | null };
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
  templateKey: string | null;
  derivedFromSourceId: string | null;
  untrusted: { title: string; repositoryName: string | null; fields: string | null; notes: string | null };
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
  untrusted: UntrustedName;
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
