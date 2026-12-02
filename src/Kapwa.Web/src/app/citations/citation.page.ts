import { Component, computed, inject } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { ApiService } from '../core/api.service';
import { CitationView } from '../core/models';
import { ImageViewer } from './image-viewer';
import { loadByRoute, scrollToFragmentWhenReady } from '../core/route-load';

@Component({
  imports: [RouterLink, ImageViewer],
  templateUrl: './citation.page.html',
})
export class CitationPage {
  private readonly api = inject(ApiService);
  private readonly params = toSignal(inject(ActivatedRoute).paramMap);

  protected readonly treeId = () => this.params()?.get('treeId') ?? '';
  protected readonly state = loadByRoute((params) =>
    this.api.citation(params.get('treeId') ?? '', params.get('citationId') ?? ''),
  );
  protected readonly readyCitation = computed(() => {
    const state = this.state();
    return state.status === 'ready' ? state.value : null;
  });

  constructor() {
    scrollToFragmentWhenReady(this.state);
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

  /** Template fields from the stored JSON as a plain key and value list. */
  protected fieldList(json: string | null): { key: string; value: string }[] {
    if (!json) {
      return [];
    }
    try {
      const parsed: unknown = JSON.parse(json);
      if (parsed === null || typeof parsed !== 'object' || Array.isArray(parsed)) {
        return [];
      }
      return Object.entries(parsed).map(([key, value]) => ({
        key,
        value: typeof value === 'string' ? value : JSON.stringify(value),
      }));
    } catch {
      return [];
    }
  }
}
