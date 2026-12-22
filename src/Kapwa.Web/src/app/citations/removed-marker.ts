import { Component, input, output } from '@angular/core';
import { HlmButton } from '@spartan-ng/helm/button';

/** Says what saving the citation does to a stored row or line, and offers to bring it back. */
@Component({
  selector: 'app-removed-marker',
  imports: [HlmButton],
  host: { class: 'flex flex-wrap items-center gap-2 text-sm' },
  template: `
    <span>{{ text() }}</span>
    <button hlmBtn variant="ghost" size="sm" type="button" (click)="undo.emit()">Undo</button>
  `,
})
export class RemovedMarker {
  readonly text = input('Will be removed');
  readonly undo = output<void>();
}
