/**
 * What a route under a tree adds to the header's trail after the tree, set as the route's `data.trail`: the record the
 * page shows, named by the route parameter that holds its ID and the path its own page lives at, and, for a page that
 * is one view of that record, what the view is called.
 */
export interface Trail {
  record: { param: string; path: string };
  view?: string;
}
