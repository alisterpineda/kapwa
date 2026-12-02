/** The camelCased views the API returns. Record text sits under `untrusted` and is only ever interpolated. */

export interface PersonView {
  id: string;
  sex: string;
  livingStatus: string;
  version: number;
  names: NameView[];
  facts: FactView[];
  relationships: RelationshipView[];
  recordPersons: LinkedRecordPersonView[];
  externalIds: ExternalIdView[];
  rejectedRecordPersons: LinkedRecordPersonView[];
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
  support: SupportView[];
  date?: DateView | null;
  place?: PlaceView | null;
  order: number;
  unsourced: boolean;
}

export interface FactParticipantView {
  personId: string;
  role: string;
  principal: boolean;
  untrusted: { roleAsWritten: string | null; nameAsWritten: string | null };
}

export interface RelationshipView {
  id: string;
  kind: string;
  relationshipType: string;
  status: string | null;
  role: string;
  otherPerson: { personId: string; untrusted: UntrustedName };
  support: SupportView[];
  order: number;
  unsourced: boolean;
}

export interface SupportView {
  supportLinkId: string;
  claimId: string;
  claimType: string;
  stance: string;
  note: string | null;
  citationId: string;
  sourceId: string;
  untrusted: {
    value: string | null;
    dateAsWritten: string | null;
    placeAsWritten: string | null;
    informant: string | null;
    sourceTitle: string | null;
  };
  date?: DateView | null;
  needsReview: boolean;
}

export interface LinkedRecordPersonView {
  recordPersonId: string;
  citationId: string;
  identityLinkId: string;
  confidence: string;
  reasoning: string | null;
  untrusted: { nameAsWritten: string | null; sourceTitle: string | null };
  sourceId: string;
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
  recordPersons: CitationRecordPersonView[];
  claims: CitationClaimView[];
  media: MediaView[];
  externalIds: ExternalIdView[];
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

export interface CitationRecordPersonView {
  id: string;
  position: number;
  untrusted: UntrustedName;
  links: RecordPersonLinkView[];
}

export interface RecordPersonLinkView {
  identityLinkId: string;
  personId: string;
  status: string;
  confidence: string;
  reasoning: string | null;
  untrusted: UntrustedName;
}

export interface CitationClaimView {
  id: string;
  position: number;
  type: string;
  quality: string;
  untrusted: {
    value: string | null;
    dateAsWritten: string | null;
    placeAsWritten: string | null;
    informant: string | null;
    sourceTitle: string | null;
  };
  participants: CitationClaimParticipantView[];
  supports: ClaimSupportView[];
  date?: DateView | null;
}

export interface CitationClaimParticipantView {
  recordPersonId: string;
  role: string;
  principal: boolean;
  untrusted: { roleAsWritten: string | null; nameAsWritten: string | null };
}

export interface ClaimSupportView {
  supportLinkId: string;
  targetType: string;
  targetId: string;
  stance: string;
  note: string | null;
  targetDeleted: boolean;
  needsReview: boolean;
  conclusionType: string | null;
  persons: { personId: string; untrusted: UntrustedName }[];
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
