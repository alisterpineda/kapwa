/** What a page shows in place of a record the tree does not have: its heading, the line under it and the link on. */
export function missingRecordNotice(el: Element): { heading?: string; words?: string; link: [string?, (string | null)?] } {
  const link = el.querySelector('app-page-notice a');
  return {
    heading: el.querySelector('app-page-notice h1')?.textContent?.trim(),
    words: el.querySelector('app-page-notice p')?.textContent?.trim(),
    link: [link?.textContent?.trim(), link?.getAttribute('href')],
  };
}
