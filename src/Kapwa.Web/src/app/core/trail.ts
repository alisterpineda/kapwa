/**
 * What a route adds to the header's trail after the sidebar item it is under, set as the route's `data.trail`: either the
 * record the page shows, named by the route parameter that holds its ID, and, for a page that is one view of that record,
 * what the view is called; or, for a page that shows no record, the page's own name. The record's own page is its ID under
 * the sidebar item's path. A list page sets none: the sidebar item alone names it.
 */
export type Trail = { record: string; view?: string } | { page: string };
