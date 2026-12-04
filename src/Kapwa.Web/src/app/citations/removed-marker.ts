import { Component, output } from '@angular/core';
import { HlmButton } from '@spartan-ng/helm/button';

/** Says a stored row goes when the citation is saved, and offers to bring it back. */
@Component({
  selector: 'app-removed-marker',
  imports: [HlmButton],
  host: { class: 'flex flex-wrap items-center gap-2 text-sm' },
  template: `
    <span>Will be removed</span>
    <button hlmBtn variant="ghost" size="sm" type="button" (click)="undo.emit()">Undo</button>
  `,
})
export class RemovedMarker {
  readonly undo = output<void>();
}
