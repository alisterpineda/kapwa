# Logo

Kapwa's mark is a K: a person's two parent lines, woven over and under a stem.

- `icon.svg`: the mark on its ube tile
- `mark.svg`: the mark alone, for light backgrounds
- `mark-dark.svg`: the mark alone, for dark backgrounds

The three hold the same two paths, as an SVG file on its own can't share another's: change the drawing in all of them together, and render `src/Kapwa.Web/public/apple-touch-icon.png` from it again.

Two bolder drawings serve small sizes: `src/Kapwa.Web/src/app/shell/logo.ts` in the sidebar, and `src/Kapwa.Web/public/favicon.svg` in the browser tab, which `favicon.ico` beside it is rendered from.
