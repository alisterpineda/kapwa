import { Component } from '@angular/core';

/**
 * Kapwa's mark, a K drawn as a person's two parent lines woven around a stem. This is the bolder drawing for small sizes,
 * which `public/favicon.svg` holds too; `docs/brand` has the full one. It takes the size of its host, and its stem the
 * text colour. The view box starts at 2.8 to centre the K, whose paths sit right of the middle.
 */
@Component({
  selector: 'app-logo',
  host: { class: 'block', 'aria-hidden': 'true' },
  template: `
    <svg viewBox="2.8 0 100 100" class="size-full">
      <path fill="currentColor" d="M43.75 84.38L43.75 56.22L25 66.43L25 84.38A9.38 9.38 0 1 0 43.75 84.38ZM43.75 15.62A9.38 9.38 0 1 0 25 15.62L25 30.85L43.75 20.64Z" />
      <path fill="var(--logo-lines)" d="M26.98 58.23L74.4 32.42A13.75 13.75 0 1 0 65.43 15.95L18.02 41.77A9.38 9.38 0 0 0 26.98 58.23ZM74.4 67.58L50 54.3L50 75.65L65.43 84.05A13.75 13.75 0 1 0 74.4 67.58Z" />
    </svg>
  `,
})
export class Logo {}
