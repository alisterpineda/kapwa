import { CitationLinkView } from '../core/models';
import { supportingCitations } from './shared-text';

function link(citationLinkId: string, citationId: string): CitationLinkView {
  return { citationLinkId, citationId, sourceId: 's1', untrusted: { sourceTitle: 'Libro' } };
}

describe('supportingCitations', () => {
  it('counts a citation linked twice once', () => {
    expect(supportingCitations({ citations: [link('l1', 'c1'), link('l2', 'c1'), link('l3', 'c2')] })).toBe(2);
  });
});
