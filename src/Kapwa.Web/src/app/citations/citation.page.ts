import { NgTemplateOutlet } from '@angular/common';
import { Component, inject } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { HlmBadge } from '@spartan-ng/helm/badge';
import { HlmCardImports } from '@spartan-ng/helm/card';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { ApiService } from '../core/api.service';
import { CitationView } from '../core/models';
import { kinWord, label } from '../core/labels';
import { LoadFailed } from '../core/load-failed';
import { RecordRef } from '../core/record-ref';
import { ImageViewer } from './image-viewer';
import { loadByRoute, namePageWhenLoaded, readyValue, scrollToFragmentWhenReady } from '../core/route-load';

@Component({
  imports: [LoadFailed, NgTemplateOutlet, RouterLink, ImageViewer, RecordRef, HlmBadge, HlmCardImports],
  templateUrl: './citation.page.html',
})
export class CitationPage {
  private readonly api = inject(ApiService);
  private readonly params = toSignal(inject(ActivatedRoute).paramMap);

  protected readonly treeId = () => this.params()?.get('treeId') ?? '';
  protected readonly state = loadByRoute((params) =>
    this.api.citation(params.get('treeId') ?? '', params.get('citationId') ?? ''),
  );
  protected readonly readyCitation = readyValue(this.state);

  constructor() {
    scrollToFragmentWhenReady(this.state);
    namePageWhenLoaded(this.state, 'citationId', (citation) => citation.source.untrusted.title);
  }

  protected readonly plain = label;

  /** The word for a parent, in lower case, by the parent's sex. */
  protected parentWord(sex: string | null): string {
    return kinWord('parent', sex).toLowerCase();
  }

  /** The locator fields that have a value, as label and text. */
  protected locators(citation: CitationView): { label: string; value: string }[] {
    const u = citation.untrusted;
    const folio = u.folio ? (citation.folioSide ? `${u.folio} (${citation.folioSide})` : u.folio) : null;
    const rows: [string, string | null][] = [
      ['Book', u.book],
      ['Folio', folio],
      ['Entry', u.entryNumber],
      ['Film', u.film],
      ['Image', u.imageNumber],
      ['URL', u.url],
      ['Accessed', citation.accessDate],
    ];
    return rows.filter((r): r is [string, string] => !!r[1]).map(([label, value]) => ({ label, value }));
  }
}
