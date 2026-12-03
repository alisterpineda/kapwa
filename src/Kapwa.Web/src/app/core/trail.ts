/**
 * What a route adds to the header's trail after "Kapwa", set as the route's `data.trail`: either the record the
 * page shows, named by the route parameter that holds its ID and the path its own page lives at, and, for a page that
 * is one view of that record, what the view is called; or, for a page that shows no record, the page's own name.
 */
export type Trail = { record: { param: string; path: string }; view?: string } | { page: string };
