# Search indexing of a public tree

Kapwa asks every search engine to stay out: a `noindex, nofollow` header on every response and a disallow-all `/robots.txt`, with no setting (README.md, "Access"). Letting search engines index a public tree was designed and deferred. This is the design, so that it is there when indexing is revisited.

## Why it was deferred

- Without server rendering, only Google indexes a client-rendered app. It renders the page in a later pass, and that pass needs each page's `/api` calls to succeed.
- Link previews stay generic, since the first HTML of every page is the same.
- A little-known self-hosted domain may get few of its pages indexed however they are rendered.
- Nearly all of the design below is still needed once server rendering exists, which would add rendered pages and real 404 answers. Building it on a client-rendered app is the less reliable route and does not save that work.

## The agreed design

- Indexing is its own admin setting, on top of public access. It is off by default, available only while public access is on, and turned off with it. Turning it on asks for confirmation, in words that carry the sentence that search engines and archives may copy what the public can read and that their copies stay after the settings change.
- It lives in a "Search engines" card between Public access and Living people. Its switch saves at once, and its other fields share a Save.
- A checkbox per kind of page: People, Places, Sources, Repositories and Citations, all ticked by default. Files and images are never indexable.
- Only record pages are indexable. Lists, the tree view, search and a person's Citations view (`?view=citations`) always get a `noindex` tag. Masked people are never indexable.
- No server-side page work. Angular sets each page's title, description and `noindex` tag in the browser, a missing page answers 200 with the tag, and link previews stay generic.
- The sitemap is a sitemap index on an API endpoint, in pages of up to 50,000 addresses, listing only indexable pages.
- The API serves `robots.txt` from the settings and always adds the `Sitemap:` line itself.
- The crawler setting offers "Google only" (the default: a `Googlebot` group allowed and every other crawler disallowed), "All crawlers" and "Custom". Custom opens a text box of rules, filled from the preset chosen before. Custom rules that block `/api` are saved with a warning that they stop Google from reading the pages.
- The `noindex` header stays on `/api` and media responses when indexing is on.

## What the code needs first

As found on 2026-12-19:

- The web app has no not-found page and no `**` route.
- A person read carries no flag saying the person is masked for the reader.
- `GET /api/access` returns only `publicAccess`, since 2026-12-24 whether the public is given source files and memos and, since 2026-12-26, whether there is a shared password and whether there is an identity provider to sign in with, so a browser with no session cannot learn the indexing settings.
- The `noindex` tag must be added only once a page's outcome is known, never while it loads, since Google may skip rendering a page whose first HTML has `noindex`.
- `robots.txt` must not disallow `/api` while indexing is on, since Google's renderer reads each page's data from it.
- A sitemap under `/api` can list pages outside `/api` only because `robots.txt` names it.
- Whether a `noindex` header on a sitemap response harms it was not confirmed.
- Absolute addresses come from the request's `Host`, as `create_citation_image_upload` and `create_source_file_upload` build theirs.
