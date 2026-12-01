import { Component, inject } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute } from '@angular/router';
import { map } from 'rxjs';

/** A placeholder until the tree page exists. */
@Component({
  template: `<p>Tree {{ treeId() }}</p>`,
})
export class TreePlaceholderPage {
  protected readonly treeId = toSignal(
    inject(ActivatedRoute).paramMap.pipe(map((params) => params.get('treeId'))),
  );
}
