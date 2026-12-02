import { Component } from '@angular/core';

/** What a page shows in place of its record when the record could not be loaded. */
@Component({
  selector: 'app-load-failed',
  template: `<p role="alert">Could not load this page. Try again.</p>`,
})
export class LoadFailed {}
